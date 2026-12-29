using System;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace Rycia.ExtendedTracking
{
    // SlimeVR's SteamVR driver exposes virtual knees and feet, but no
    // independent lower-leg roles. Subscribe only to the loopback server.
    internal sealed class SlimeFeed : IDisposable
    {
        // SolarXR MessageBundle > StartDataFeed, 11 ms, devices with
        // tracker info/status/rotation/position/reference-adjusted rotation,
        // and bones. No RPCs, changes to the server, or tracker identifiers.
        static readonly byte[] Request={
            12,0,0,0,6,0,8,0,4,0,0,0,8,0,0,0,
            4,0,0,0,1,0,0,0,12,0,0,0,8,0,12,0,
            4,0,8,0,8,0,0,0,2,0,0,0,12,0,0,0,
            6,0,8,0,4,0,0,0,8,0,0,0,4,0,0,0,
            1,0,0,0,16,0,0,0,12,0,20,0,4,0,8,0,
            0,0,16,0,12,0,0,0,11,0,0,0,20,0,0,0,
            0,0,0,0,1,0,0,0,8,0,12,0,4,0,8,0,
            8,0,0,0,32,0,0,0,1,0,0,0,22,0,40,0,
            4,0,8,0,12,0,16,0,0,0,0,0,0,0,0,0,
            36,0,0,0,24,0,0,0,1,0,0,0,1,0,0,0,
            1,0,0,0,1,0,0,0,0,0,0,0,0,0,0,0,
            0,0,0,0,0,0,0,0,1,0,0,0,
        };

        internal struct Frame
        {
            public Pose head;
            public Vector3 left,right;
            public Quaternion lShin,rShin,lFoot,rFoot;
            public int mask;
            public long time;
        }

        // Only the fields needed from the SolarXR FlatBuffers schema.
        // Validate offsets against this message, never the receive buffer size.
        internal struct Reader
        {
            readonly byte[] bytes;
            readonly int size;
            public Reader(byte[] bytes,int size) { this.bytes=bytes; this.size=size; }
            int At(int p,int n)
            {
                if(p<0 || p>size-n) throw new InvalidDataException();
                return p;
            }
            int Int(int p)=>BitConverter.ToInt32(bytes,At(p,4));
            int Short(int p)=>BitConverter.ToUInt16(bytes,At(p,2));
            int Ref(int p)=>p==0 ? 0 : At(checked(p+Int(p)),4);
            int Field(int table,int i)
            {
                if(table==0) return 0;
                int v=checked(table-Int(table)), index=4+2*i;
                int offset=index<Short(v) ? Short(v+index) : 0;
                return offset==0 ? 0 : At(table+offset,1);
            }
            int Byte(int t,int i) { int p=Field(t,i); return p==0 ? 0 : bytes[p]; }
            int Count(int t,int i,out int start)
            {
                int p=Ref(Field(t,i));
                start=p+4;
                int n=p==0 ? 0 : Int(p);
                if(n<0 || n>256) throw new InvalidDataException();
                At(start,n*4);
                return n;
            }
            float Float(int p)=>BitConverter.ToSingle(bytes,At(p,4));
            Vector3 Position(int p)=>new Vector3(Float(p),Float(p+4),-Float(p+8));
            Quaternion Rotation(int p)=>new Quaternion(-Float(p),-Float(p+4),Float(p+8),Float(p+12));

            public Frame Read()
            {
                Frame frame=default;
                int n=Count(Int(0),0,out int headers);
                for(int h=0;h<n;h++)
                {
                    int header=Ref(headers+4*h);
                    if(Byte(header,0)!=3) continue; // DataFeedUpdate
                    int update=Ref(Field(header,1));
                    int devices=Count(update,0,out int list);
                    for(int i=0;i<devices;i++)
                    {
                        int count=Count(Ref(list+4*i),4,out int entries);
                        for(int j=0;j<count;j++)
                        {
                            int t=Ref(entries+4*j);
                            if(Byte(t,2)!=2) continue; // OK
                            int info=Ref(Field(t,1)), part=Byte(info,1);
                            if(part==1)
                            {
                                int p=Field(t,4), r=Field(t,3);
                                if(p!=0 && r!=0) { frame.head=new Pose(Position(p),Rotation(r)); frame.mask|=2; }
                                continue;
                            }
                            int adjusted=Field(t,9);
                            if(part<8 || part>11 || adjusted==0 || Byte(info,5)!=0) continue;
                            var q=Rotation(adjusted);
                            if(part==8) frame.lShin=q;
                            if(part==9) frame.rShin=q;
                            if(part==10) frame.lFoot=q;
                            if(part==11) frame.rFoot=q;
                            frame.mask|=1<<part;
                        }
                    }
                    // IMUs have rotation only. The start of the corresponding
                    // foot bone is the reconstructed ankle, not the toe.
                    int bones=Count(update,2,out int poses);
                    for(int i=0;i<bones;i++)
                    {
                        int t=Ref(poses+4*i), part=Byte(t,0), p=Field(t,3);
                        if((part!=10 && part!=11) || p==0) continue;
                        if(part==10) frame.left=Position(p); else frame.right=Position(p);
                        frame.mask|=1<<(part+2);
                    }
                    frame.time=Stopwatch.GetTimestamp();
                    break;
                }
                return frame;
            }
        }

        readonly object sync=new object();
        Frame pending,current;
        Quaternion yaw;
        Vector3 eye;
        CancellationTokenSource stop;
        Task task;
        float nextTry;
        long started;
        bool warned;
        async Task Listen(CancellationToken token)
        {
            using(var ws=new ClientWebSocket())
            {
                ws.Options.Proxy=null;
                using(var register=token.Register(ws.Abort))
                {
                    await ws.ConnectAsync(new Uri("ws://127.0.0.1:21110/"),token).ConfigureAwait(false);
                    await ws.SendAsync(new ArraySegment<byte>(Request),WebSocketMessageType.Binary,true,token).ConfigureAwait(false);
                    var bytes=new byte[65536];
                    while(!token.IsCancellationRequested)
                    {
                        int size=0;
                        WebSocketReceiveResult result;
                        do
                        {
                            if(size==bytes.Length) return;
                            result=await ws.ReceiveAsync(new ArraySegment<byte>(bytes,size,bytes.Length-size),token).ConfigureAwait(false);
                            if(result.MessageType==WebSocketMessageType.Close) return;
                            size+=result.Count;
                        } while(!result.EndOfMessage);
                        if(result.MessageType!=WebSocketMessageType.Binary) continue;
                        var frame=new Reader(bytes,size).Read();
                        if(frame.time!=0) lock(sync) if(!token.IsCancellationRequested) pending=frame;
                    }
                }
            }
        }

        static bool Unit(Quaternion q)=>Mathf.Abs(Quaternion.Dot(q,q)-1)<.02f;
        internal void Poll(Pose head,bool enabled)
        {
            if(!enabled) { Dispose(); return; }
            if(task!=null && !task.IsCompleted)
            {
                long last;
                lock(sync) last=pending.time;
                if(Stopwatch.GetTimestamp()-Math.Max(started,last)>Stopwatch.Frequency*5)
                {
                    Dispose();
                    nextTry=Time.unscaledTime+3;
                }
            }
            if(task!=null && task.IsCompleted)
            {
                if(task.IsFaulted && !warned)
                {
                    Debug.LogWarning("[ExtendedTrackers] Local SlimeVR feed unavailable, retrying. "+task.Exception.GetBaseException().Message);
                    warned=true;
                }
                Dispose();
                nextTry=Time.unscaledTime+3;
            }
            if(task==null && Time.unscaledTime>=nextTry)
            {
                nextTry=Time.unscaledTime+5;
                try
                {
                    var processes=System.Diagnostics.Process.GetProcessesByName("slimevr");
                    foreach(var process in processes) process.Dispose();
                    if(processes.Length==0) return;
                }
                catch(System.ComponentModel.Win32Exception) { return; }
                started=Stopwatch.GetTimestamp();
                stop=new CancellationTokenSource();
                var token=stop.Token;
                task=Task.Run(()=>Listen(token));
            }
            lock(sync) current=pending;
            if((current.mask&2)==0 || !Unit(current.head.rotation) ||
                Stopwatch.GetTimestamp()-current.time>Stopwatch.Frequency/4)
            {
                current.mask=0;
                return;
            }
            eye=head.position;
            yaw=TrackingSpace.YawDifference(head.rotation,current.head.rotation);
        }

        internal bool TryAnkle(int side,out Pose pose)
        {
            var q=side==0 ? current.lShin : current.rShin;
            int signals=((1<<8)|(1<<12))<<side;
            pose=default;
            if((current.mask&signals)!=signals || !Unit(q)) return false;
            var relative=(side==0 ? current.left : current.right)-current.head.position;
            pose=new Pose(eye+yaw*relative,yaw*q);
            return true;
        }

        internal Quaternion? Foot(int side)
        {
            var q=side==0 ? current.lFoot : current.rFoot;
            if((current.mask&(1<<(10+side)))==0 || !Unit(q)) return null;
            return yaw*q;
        }

        public void Dispose()
        {
            if(stop==null) return;
            stop.Cancel();
            stop.Dispose();
            task=null;
            stop=null;
            lock(sync) current=pending=default;
        }
    }
}
