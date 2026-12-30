using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using RootMotion.FinalIK;
namespace Rycia.ExtendedTracking
{
    class Menu
    {
        public static void Install(TrackerBridge bridge) {}
        public static void Remove() {}
        public static System.Type Rig;
        public static System.Reflection.MethodInfo RefreshNodes;
        public GameObject page;
        public void Refresh(string a, string b) {}
    }
    public sealed partial class TrackerBridge
    {
        static void Require(bool ok,string reason) { if (!ok) throw new System.Exception(reason); }
        static void Signal(TrackedDevice d,float value)
        {
            using(StateEvent.From(d,out var ev))
            {
                d.isTracked.WriteValueIntoEvent(value,ev);
                InputState.Change(d,ev);
            }
        }
        static TrackedDevice Join(string role)
        {
            var d=(TrackedDevice)InputSystem.AddDevice("XRTracker");
            InputSystem.SetDeviceUsage(d,role);
            InputSystem.Update();
            InputState.Change(d.trackingState,3);
            InputState.Change(d.deviceRotation,Quaternion.identity);
            InputState.Change(d.devicePosition,Vector3.up);
            Signal(d,1f);
            return d;
        }
        public static void InputTest()
        {
            InputSystem.RegisterLayout<TrackedDevice>("XRTracker");
            var obj=new GameObject("test");
            var bridge=obj.AddComponent<TrackerBridge>();
            if(bridge.map==null)bridge.Awake();
            bridge.avatar=obj.AddComponent<VRIK>();
            var r=bridge.avatar.references;
            r.leftForearm=r.rightForearm=r.leftCalf=r.rightCalf=r.leftFoot=r.rightFoot=r.pelvis=r.chest=obj.transform;
            bridge.solver=bridge.avatar.solver;
            bridge.solver.spine.headTarget=obj.transform;
            bridge.origin=obj.transform;
            bridge.head=obj.transform;
            bridge.driver=new ExtraGoals(bridge.solver,r,obj.transform);
            for(int i=0;i<15;i++)
            {
                if(i==10)continue;
                Require(bridge.Read(i)=="Unassigned","startup "+i);
                var d=Join(Roles[i]);
                Require(bridge.Read(i)=="Tracked" || bridge.Read(i)=="Calibrate","late join "+i+" "+bridge.Read(i));
                Signal(d,0f);
                Require(bridge.Read(i)=="No signal","loss");
                Signal(d,1f);
                Require(bridge.Read(i)=="Tracked" || bridge.Read(i)=="Calibrate","signal return");
                InputSystem.RemoveDevice(d);
                Require(bridge.Read(i)=="Lost","removal");
                d=Join(Roles[i]);
                Require(bridge.Read(i)=="Tracked" || bridge.Read(i)=="Calibrate","reconnect");
                bridge.options.fbt=false;
                Require(bridge.Read(i)=="Off","master");
                bridge.options.fbt=true;
                InputSystem.RemoveDevice(d);
            }
            Require(Targets.Length==14,"menu destinations");
            // The final world rotation must survive a tilted parent and
            // the solver's incoming flexion, including rotations past 90°.
            var parent=new GameObject("tilted parent").transform;
            var endpoint=new GameObject("endpoint").transform;
            endpoint.SetParent(parent,false);
            endpoint.localPosition=Vector3.up;
            float before=0;
            for(int pitch=-180; pitch<=180; pitch+=3)
            {
                parent.rotation=Quaternion.Euler(pitch,32,-19);
                var point=endpoint.position;
                var rotation=Quaternion.Euler(-pitch,-80,pitch/2);
                bridge.LockRotation(endpoint,rotation,ref before);
                Require(Quaternion.Angle(endpoint.rotation,rotation)<.1f,"endpoint rotation");
                Require(Vector3.Distance(point,endpoint.position)<.0001f,"endpoint moved");
            }
            Object.DestroyImmediate(parent.gameObject);
            int pairs=0;
            for(int i=0;i<Roles.Length;i++)
            {
                if(i==10) continue;
                foreach(string source in Sources)
                {
                    if(source==null) continue;
                    bridge.options.mapping[i]=source;
                    int index=System.Array.IndexOf(Sources,source);
                    Require(bridge.SourceIndex(i)==index,"assignment "+source);
                    if(index<15 && index!=i) Require(bridge.SourceIndex(index)==-1,"double use");
                    var device=Join(source);
                    Require(bridge.Read(i)=="Calibrate","mapped "+source+" to "+Roles[i]);
                    InputSystem.RemoveDevice(device);
                    pairs++;
                }
                bridge.options.mapping[i]=null;
            }
            Debug.Log("PASS source mapping "+pairs+" pairs");
            Require(SteamPoses.Role("human://UPPER_CHEST",Roles)==12 && SteamPoses.Role("human://SPINE",Roles)==11 &&
                SteamPoses.Role("human://CHEST",Roles)==4 && SteamPoses.Role("human://WAIST",Roles)==7,"role isolation");
            Require(System.Runtime.InteropServices.Marshal.SizeOf<SteamPoses.TrackingPose>()==80,"SteamVR ABI");
            var sample=new SteamPoses.TrackingPose{a=1,e=1,k=1,x=1,y=2,z=3}.UnityPose();
            Require(sample.position==new Vector3(1,2,-3) && sample.rotation==Quaternion.identity,"coordinates");
            for(int degrees=0;degrees<360;degrees+=15)
            {
                var yaw=Quaternion.Euler(0,degrees,0);
                var hmd=new Pose(new Vector3(1,1.6f,-3),yaw);
                var head=new Vector3(2,1.7f,4);
                var mount=Quaternion.Euler(33,61,178);
                var offset=new Vector3(.12f,-1.5f,.04f);
                var source=new Pose(hmd.position+yaw*offset,yaw*mount);
                var resolved=SteamPoses.Relative(source,hmd,head,Quaternion.Inverse(yaw));
                Require(Vector3.Distance(resolved.position,head+offset)<.0001f &&
                    Quaternion.Angle(resolved.rotation,mount)<.1f,"SteamVR alignment");
            }
            var profile=new Profile {avatar="Test",mask=1023,height=1.62f};
            profile.offsets[1]=new Pose(Vector3.right,Quaternion.identity);
            profile.alignment[0]=Quaternion.Euler(15,30,60);
            bridge.data.profiles.Add(profile);
            bridge.options.fbt=false;
            var temp=System.IO.Path.Combine(Application.temporaryCachePath,"TrackerProfile-Test.json");
            System.IO.File.WriteAllText(temp,Storage.Write(bridge.data));
            var restored=Storage.Read<Data>(System.IO.File.ReadAllText(temp));
            Require(!restored.settings.fbt && restored.profiles[0].offsets[1].position==Vector3.right &&
                Quaternion.Angle(profile.alignment[0],restored.profiles[0].alignment[0])<.1f,"persistence");
            Debug.Log("PASS startup empty, late join, signal loss/return, device removal/rejoin and master toggle for 14 roles, JSON calibration round trip");
        }
    }
}
