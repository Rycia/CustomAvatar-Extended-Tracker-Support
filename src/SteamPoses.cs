using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
#if !LEGACY_129
using UnityEngine.InputSystem;
#else
using Valve.VR;
#endif
using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace Rycia.ExtendedTracking
{
    // SteamVR's native SlimeVR driver may not register HTC OpenXR paths.
    // Read only named SlimeVR trackers. Never issue driver or binding changes.
    internal sealed class SteamPoses : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct TrackingPose
        {
            public float a,b,c,x,d,e,f,y,g,h,k,z;
            public Vector3 velocity,angular;
            public int result;
            public byte valid,connected;
            public Pose UnityPose() => new Pose(new Vector3(x,y,-z),
                Quaternion.LookRotation(new Vector3(-c,-f,k),new Vector3(b,e,-h)));
        }

#if !LEGACY_129
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll",ExactSpelling=true)] static extern IntPtr GetProcAddress(IntPtr module,string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr library);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint Init(ref int error,int kind);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Shutdown();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Interface(string name,ref int error);
        delegate void Poses(int origin,float prediction,[Out] TrackingPose[] result,uint size);
        delegate uint Property(uint device,int key,StringBuilder value,uint size,ref int error);
#endif
        JObject assignments;
#if !LEGACY_129
        IntPtr module;
        Shutdown shutdown;
        Poses poses;
        Property property;
#else
        readonly TrackedDevicePose_t[] samples=new TrackedDevicePose_t[64];
#endif
        readonly TrackingPose[] devices=new TrackingPose[64];
        readonly int[] indices=new int[TrackerBridge.Sources.Length];
        readonly Dictionary<string,int> devicesBySerial=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        internal IEnumerable<string> Serials => devicesBySerial.Keys;
        internal bool requested;
#if !LEGACY_129
        delegate int DeviceClass(uint index);
        DeviceClass deviceClass;
        float scanAt, tryAt;
        bool attempted,ready,onlyManual;
#else
        float scanAt,tryAt;
        bool ready;
#endif
        Pose hmd;
        Quaternion align;
#if !LEGACY_129
        T Export<T>(string name) where T:Delegate => Marshal.GetDelegateForFunctionPointer<T>(GetProcAddress(module,name));

        void Open()
        {
            attempted=true;
            if (IntPtr.Size!=8 || Marshal.SizeOf<TrackingPose>()!=80 || GetModuleHandleW("openvr_api.dll")!=IntPtr.Zero) return;
            string steam=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam");
            var path=Path.Combine(steam,"steamapps","common","SteamVR","bin","win64","openvr_api.dll");
            if (!File.Exists(path) || !File.Exists(Path.Combine(steam,"config","steamvr.vrsettings"))) return;
            assignments=JObject.Parse(File.ReadAllText(Path.Combine(steam,"config","steamvr.vrsettings")))["trackers"] as JObject;
            if (assignments==null) return;
            bool slime=false;
            foreach(var pair in assignments.Properties())
                if(pair.Name.StartsWith("/devices/slimevr/")) slime=true;
            if(!slime && !requested) { onlyManual=true; attempted=false; return; }
            module=LoadLibraryW(path);
            if (module==IntPtr.Zero) return;
            var close=Export<Shutdown>("VR_ShutdownInternal");
            int error=0;
            Export<Init>("VR_InitInternal")(ref error,3); // Background client only
            if (error!=0) { Dispose(); return; }
            shutdown=close;
            var table=Export<Interface>("VR_GetGenericInterface")("FnTable:IVRSystem_022",ref error);
            if (error!=0 || table==IntPtr.Zero) { Dispose(); return; }
            // Valve openvr_capi.h v1.26.7, VR_IVRSystem_FnTable.
            poses=Marshal.GetDelegateForFunctionPointer<Poses>(Marshal.ReadIntPtr(table,11*IntPtr.Size));
            deviceClass=Marshal.GetDelegateForFunctionPointer<DeviceClass>(Marshal.ReadIntPtr(table,19*IntPtr.Size));
            property=Marshal.GetDelegateForFunctionPointer<Property>(Marshal.ReadIntPtr(table,27*IntPtr.Size));
            Debug.Log("[ExtendedTrackers] SteamVR background pose source ready");
        }
#else
        // Use Beat Saber's running OpenVR session. Never initialize or shut it down.
        bool ReadGamePoses()
        {
            if(Time.unscaledTime<tryAt) return false;
            if(!string.Equals(UnityEngine.XR.XRSettings.loadedDeviceName,"OpenVR",StringComparison.OrdinalIgnoreCase)
                || OpenVR.System==null)
            {
                tryAt=Time.unscaledTime+2;
                return false;
            }
            if(assignments==null)
            {
                assignments=new JObject();
                string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    "Steam","config","steamvr.vrsettings");
                if(File.Exists(path)) assignments=JObject.Parse(File.ReadAllText(path))["trackers"] as JObject ?? assignments;
                Debug.Log("[ExtendedTrackers] Reading trackers through game OpenVR");
            }
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding,0,samples);
            for(int i=0;i<samples.Length;i++)
            {
                var pose=samples[i];
                var m=pose.mDeviceToAbsoluteTracking;
                devices[i]=new TrackingPose {
                    a=m.m0,b=m.m1,c=m.m2,x=m.m3,d=m.m4,e=m.m5,f=m.m6,y=m.m7,
                    g=m.m8,h=m.m9,k=m.m10,z=m.m11,result=(int)pose.eTrackingResult,
                    valid=(byte)(pose.bPoseIsValid?1:0),connected=(byte)(pose.bDeviceIsConnected?1:0)
                };
            }
            return true;
        }

#endif
        internal static int Role(string serial,string[] names)
        {
            if (!serial.StartsWith("human://",StringComparison.OrdinalIgnoreCase)) return -1;
            string part=serial.Substring(8).Replace("_","");
            for(int i=0;i<names.Length;i++)
                if (string.Equals(names[i],part,StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

#if !LEGACY_129
        internal void Poll(Pose head,string[] names,InputAction[] actions)
#else
        internal void Poll(Pose head,string[] names)
#endif
        {
            ready=false;
            try
            {
#if !LEGACY_129
                if (!attempted && (!onlyManual || requested) && Time.unscaledTime>=tryAt)
                {
                    tryAt=Time.unscaledTime+3;
                    bool missing=false;
                    for(int i=0;i<15;i++)
                    {
                        if (i==5 || i==6 || (i>=10 && i<=12)) continue;
                        var controls=actions[i].controls;
                        bool live=false;
                        for(int k=0;k<controls.Count;k++)
                            if (controls[k].device is TrackedDevice d && d.added && d.isTracked.isPressed) live=true;
                        if(!live) missing=true;
                    }
                    if (missing || requested)
                    {
                        var servers=System.Diagnostics.Process.GetProcessesByName("vrserver");
                        foreach (var server in servers) server.Dispose();
                        if (servers.Length>0) Open();
                    }
                }
                if (poses==null) return;
                poses(1,0,devices,64);
#else
                if (!ReadGamePoses()) return;
#endif
                if (devices[0].valid==0) return;
                if (Time.unscaledTime>=scanAt)
                {
                    scanAt=Time.unscaledTime+1;
                    Array.Clear(indices,0,indices.Length);
                    devicesBySerial.Clear();
                    var buffer=new StringBuilder(256);
                    for(uint j=1;j<64;j++)
                    {
#if !LEGACY_129
                        if(devices[j].connected==0 || deviceClass(j)!=3) continue;
                        int error=0;
                        buffer.Clear();
                        property(j,1002,buffer,256,ref error);
                        if(error!=0) continue;
#else
                        if(devices[j].connected==0 || OpenVR.System.GetTrackedDeviceClass(j)!=ETrackedDeviceClass.GenericTracker) continue;
                        var error=ETrackedPropertyError.TrackedProp_Success;
                        buffer.Clear();
                        OpenVR.System.GetStringTrackedDeviceProperty(j,ETrackedDeviceProperty.Prop_SerialNumber_String,buffer,256,ref error);
                        if(error!=ETrackedPropertyError.TrackedProp_Success) continue;
#endif
                        string serial=buffer.ToString();
                        if(string.IsNullOrWhiteSpace(serial)) continue;
                        devicesBySerial[serial]=(int)j;
                        int i=Role(serial,names);
                        foreach(var pair in assignments.Properties())
                        {
                            if (!pair.Name.EndsWith("/"+serial,StringComparison.OrdinalIgnoreCase)) continue;
                            string role=(string)pair.Value;
                            if(role!=null && role.StartsWith("TrackerRole_") && role!="TrackerRole_None")
                                i=Array.IndexOf(names,role.Substring(12));
                            break;
                        }
                        if(i>=0) indices[i]=indices[i]==0?(int)j:-1;
                    }
                }
                hmd=devices[0].UnityPose();
                align=TrackingSpace.YawDifference(head.rotation,hmd.rotation);
                origin=head.position;
                ready=true;
            }
#if !LEGACY_129
            catch(Exception e) { attempted=true; Debug.LogWarning("[ExtendedTrackers] SteamVR fallback unavailable: "+e.Message); Dispose(); }
#else
            catch(Exception e) { tryAt=Time.unscaledTime+5; Debug.LogWarning("[ExtendedTrackers] Game OpenVR unavailable: "+e.Message); }
#endif
        }
        Vector3 origin;
        internal bool IsSlimeFoot(int side) => ready && indices[8+side]>0 &&
            devicesBySerial.TryGetValue(side==0?"human://LEFT_FOOT":"human://RIGHT_FOOT",out int j) && indices[8+side]==j;

        internal bool Claimed(int source,string[] mappings)
        {
            if(!ready || indices[source]<=0) return false;
            foreach(var key in mappings)
                if(key!=null && key.StartsWith(TrackerBridge.DevicePrefix,StringComparison.Ordinal) &&
                    devicesBySerial.TryGetValue(key.Substring(TrackerBridge.DevicePrefix.Length),out int index) &&
                    indices[source]==index) return true;
            return false;
        }

        internal bool TryRead(int i,string serial,out Pose pose)
        {
            pose=Pose.identity;
            int j;
            if(serial==null) j=indices[i];
            else if(!devicesBySerial.TryGetValue(serial,out j)) return false;
            if (!ready || j<=0 || devices[j].connected==0 || devices[j].valid==0 || devices[j].result!=200) return false;
            pose=Relative(devices[j].UnityPose(),hmd,origin,align);
            return true;
        }

        internal static Pose Relative(Pose source,Pose hmd,Vector3 head,Quaternion yaw) =>
            new Pose(head+yaw*(source.position-hmd.position),yaw*source.rotation);

        public void Dispose()
        {
#if !LEGACY_129
            poses=null;
            ready=false;
            shutdown?.Invoke();
            shutdown=null;
            if(module!=IntPtr.Zero) FreeLibrary(module);
            module=IntPtr.Zero;
#else
            ready=false;
#endif
        }
    }
}
