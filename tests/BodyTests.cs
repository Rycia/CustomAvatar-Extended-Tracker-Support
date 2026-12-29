using UnityEngine;
using RootMotion.FinalIK;
using System.Linq;
using Rycia.ExtendedTracking;
public static class BodyTests
{
    static void Require(bool ok,string reason) { if(!ok) throw new System.Exception(reason); }
    public static void Run()
    {
        Require(new Options().shoulderStrength==25 && LimbMath.Shoulder(25)==.25f,"shoulder default");
        Require(LimbMath.Shoulder(-1)==0 && LimbMath.Shoulder(110)==1,"shoulder endpoints");
        Require(LimbMath.Elbow(-.2f,0,1)==0,"inward elbow");
        Require(LimbMath.Roll(-179,80,.01f)==80,"roll discontinuity");
        Require(LimbMath.SkinRoll(-179,179,.01f,0)==181 && LimbMath.SkinRoll(179,-179,.01f,1)==-181,
            "twist reversed across palm-up");
        Require(LimbMath.TwistFraction(.1f)==0 && LimbMath.TwistFraction(1)==1,"twist endpoints");
        for(int i=0;i<100;i++) Require(LimbMath.TwistFraction(i*.01f)<=LimbMath.TwistFraction((i+1)*.01f),
            "non-monotone twist");
        foreach(int mode in new[]{0,1,2})
        for(int inputs=0;inputs<16;inputs++)
        {
            var gate=new StartGate();
            bool l=(inputs&3)!=0, r=(inputs&12)!=0;
            Require(!gate.Start(mode,true,true,0),"early");
            Require(!gate.Start(mode,false,false,4.99f),"ready");
            Require(gate.Start(mode,l,r,5)==(mode==0 || (mode==1 ? l||r : l&&r)),"trigger");
        }
        foreach(var path in System.IO.File.ReadAllLines("avatars.txt"))
        {
            var bundle=AssetBundle.LoadFromFile(path);
            var asset=bundle.LoadAllAssets<GameObject>().First();
            Check(asset);
            bundle.Unload(true);
        }
    }

    static void Check(GameObject asset)
    {
        var o=Object.Instantiate(asset);
        var r=new VRIK.References();
        var manager=o.GetComponentsInChildren<MonoBehaviour>(true).First(x=>x && x.GetType().GetField("references_head")!=null);
        foreach(var field in typeof(VRIK.References).GetFields())
        {
            var source=manager.GetType().GetField("references_"+field.Name);
            if(source!=null)field.SetValue(r,source.GetValue(manager));
        }
        var body=new Body(r,o.GetComponentInChildren<Animator>(true));
        // A straight leg has no spare length. Both directions must create
        // visible sideways motion without dragging the ankle or flipping back.
        foreach(int side in new[]{0,1})
        foreach(int direction in new[]{-1,1})
        {
            var thigh=side==0?r.leftThigh:r.rightThigh;
            var calf=side==0?r.leftCalf:r.rightCalf;
            var foot=side==0?r.leftFoot:r.rightFoot;
            float length=Vector3.Distance(thigh.position,calf.position)+Vector3.Distance(calf.position,foot.position);
            var target=thigh.position+Vector3.down*length;
            var sensor=(target+thigh.position)*.5f+Vector3.right*(direction*.105f);
            for(int frame=0;frame<60;frame++)
            {
                body.Snapshot();
                body.Leg(side,target,Quaternion.identity,Quaternion.identity,sensor,Quaternion.identity,.85f,0,1f/90);
                Require(Vector3.Distance(target,foot.position)<.0001f,"straight leg ankle drift");
                if(frame==59)
                {
                    var delta=calf.position-thigh.position;
                    Require(delta.x*direction>.02f && delta.z>0,"lateral knee response");
                    Require(delta.magnitude+Vector3.Distance(calf.position,target)<=length*1.035f+.0001f,"leg stretch");
                }
                body.Restore();
            }
        }
        // Rotate an identical planted-foot pose through supine and side
        // positions. A large inward movement should survive the pose change
        // even if the tracker rotation still reports a neutral knee.
        for(int side=0;side<2;side++)
        foreach(float pitch in new[]{0f,-89f,-90f,-91f})
        foreach(float roll in new[]{0f,90f,-90f})
        {
            var thigh=side==0?r.leftThigh:r.rightThigh;
            var calf=side==0?r.leftCalf:r.rightCalf;
            var foot=side==0?r.leftFoot:r.rightFoot;
            float l=Vector3.Distance(thigh.position,calf.position);
            float lower=Vector3.Distance(calf.position,foot.position);
            float reach=(l+lower)*.65f;
            float along=(reach*reach+l*l-lower*lower)/(2*reach);
            float radius=Mathf.Sqrt(l*l-along*along);
            var basis=Quaternion.Euler(pitch,37,roll);
            var target=thigh.position+basis*Vector3.down*reach;
            for(int frame=0;frame<180;frame++)
            {
                float tilt=Mathf.Clamp01((frame-30)/60f)*(side==0?60:-60);
                var pole=Quaternion.AngleAxis(tilt,Vector3.up)*Vector3.forward;
                var sensor=thigh.position+basis*(Vector3.down*along+pole*radius);
                body.Snapshot();
                body.Leg(side,target,basis,basis,sensor,basis,.85f,0,1f/90);
                Require(Vector3.Distance(target,foot.position)<.0001f,"planted ankle drift");
                if(frame>150)
                    Require(Vector3.Distance(sensor,calf.position)<radius*.03f,"inward knee error when reclining");
                body.Restore();
            }
        }
        // Cross each leg with and without an incoming half-turn. The
        // final roll of both segments should be independent of that input.
        for(int side=0;side<2;side++)
        {
            var thigh=side==0?r.leftThigh:r.rightThigh;
            var calf=side==0?r.leftCalf:r.rightCalf;
            var foot=side==0?r.leftFoot:r.rightFoot;
            var target=thigh.position+new Vector3(side==0?.32f:-.32f,-.52f,.18f)*body.LegLength;
            var normalThigh=Quaternion.identity;
            var normalCalf=Quaternion.identity;
            for(int flip=0;flip<2;flip++)
            {
                var trial=new Body(r,o.GetComponentInChildren<Animator>(true));
                trial.Snapshot();
                var footRotation=foot.rotation;
                if(flip==1)
                {
                    thigh.rotation=Quaternion.AngleAxis(179,calf.position-thigh.position)*thigh.rotation;
                    calf.rotation=Quaternion.AngleAxis(179,foot.position-calf.position)*normalCalf;
                }
                trial.Leg(side,target,footRotation,Quaternion.identity,null,null,1,0,1f/90);
                Require(Vector3.Distance(target,foot.position)<.0001f,"crossed ankle drift");
                if(flip==0) { normalThigh=thigh.rotation; normalCalf=calf.rotation; }
                else
                {
                    Require(Quaternion.Angle(normalThigh,thigh.rotation)<.2f,"thigh inverted");
                    Require(Quaternion.Angle(normalCalf,calf.rotation)<.2f,"shin inverted");
                }
                trial.Restore();
            }
        }
        // Use a nonzero palm depth and a full controller roll. Wrist limits
        // must never rotate the grip away from the controller.
        for(int side=0;side<2;side++)
        {
            var start=side==0?r.leftUpperArm:r.rightUpperArm;
            var elbow=side==0?r.leftForearm:r.rightForearm;
            var wrist=side==0?r.leftHand:r.rightHand;
            float sign=side==0?-1:1;
            float length=body.ArmLength(side);
            var offset=new Vector3(.056f*sign,-.022f,.026f);
            var tracker=start.position+Vector3.forward*(length*.42f)+Vector3.right*(sign*length*.25f);
            // A strap below an extended elbow must not roll the upper
            // arm down when the tracker still reports a neutral T-pose.
            var extended=start.position+Vector3.right*(length*sign);
            var strap=(start.position+extended)*.5f+Vector3.down*.09f;
            var upperRest=start.rotation;
            var neutral=new Body(r,o.GetComponentInChildren<Animator>(true));
            for(int frame=0;frame<60;frame++)
            {
                neutral.Snapshot();
                neutral.Arm(side,extended,Quaternion.identity,Quaternion.identity,1,false,1f/90,
                    false,null,strap,.9f,0,null,Quaternion.identity);
                if(frame==59) upperRest=start.rotation;
                neutral.Restore();
            }
            for(int frame=0;frame<60;frame++)
            {
                neutral.Snapshot();
                neutral.Arm(side,extended,Quaternion.identity,Quaternion.identity,1,false,1f/90,
                    false,null,null,.9f,0);
                if(frame==59) Require(Quaternion.Angle(upperRest,start.rotation)<.5f,"extended upper-arm roll");
                neutral.Restore();
            }
            foreach(float angle in new[]{0f,90f,-90f})
            {
                var turn=Quaternion.AngleAxis(angle,Vector3.right*sign);
                var center=extended+turn*offset;
                for(int frame=0;frame<60;frame++)
                {
                    neutral.Snapshot();
                    neutral.Arm(side,center,turn,Quaternion.identity,1,false,1f/90,
                        true,null,strap,.9f,0,offset,Quaternion.identity);
                    Require(Quaternion.Angle(upperRest,start.rotation)<.5f,"wrist turned upper arm");
                    Require(Quaternion.Angle(wrist.rotation,turn)<.1f,"straight-arm wrist rotation");
                    Require(Vector3.Distance(wrist.position+wrist.rotation*offset,center)<.0001f,"straight-arm grip");
                    neutral.Restore();
                }
            }
            var target=start.position+Vector3.forward*(length*.82f);
            for(int frame=0;frame<=180;frame++)
            {
                body.Snapshot();
                var turn=Quaternion.AngleAxis(2*frame,Vector3.forward)*Quaternion.Euler(0,-sign*90,0);
                var grip=target+turn*offset;
                body.Arm(side,grip,turn,Quaternion.identity,1,false,1f/90,true,null,tracker,.9f,0,offset);
                Require(Quaternion.Angle(wrist.rotation,turn)<.1f,"limited hand rotation");
                Require(Vector3.Distance(wrist.position+wrist.rotation*offset,grip)<.0001f,"palm moved");
                if(frame>60)
                {
                    var bend=elbow.position-start.position;
                    Require(bend.x*sign>0 && Mathf.Abs(bend.y)<length*.03f,"elbow drop or inversion");
                }
                body.Restore();
            }
        }
        var ankle=r.leftFoot.position;
        var pelvis=r.pelvis.position;
        var spine=r.spine.position;
        var hand=r.leftHand.position;
        float maxReach=0,maxKnee=0,minForward=1,maxStep=0;
        int frames=0;
        foreach(int hz in new[]{72,90,120,144})
        foreach(float cm in new[]{-2.54f,0f,2.54f})
        foreach(int mode in new[]{0,1,2,3})
        {
            float prev=0;
            for(int j=0;j<hz*2;j++)
            {
                float t=(float)j/hz*Mathf.PI;
                float dt=1f/hz;
                frames++;
                body.Snapshot();
                var head=r.head.position;
                body.Proportions(cm*.01f);
                Require(Vector3.Distance(r.spine.position,spine)<.0001f &&
                    Mathf.Abs(r.pelvis.position.y-pelvis.y-cm*.01f)<.0001f,"leg vs torso");
                body.Spine(Quaternion.identity,Quaternion.Euler(0,30*Mathf.Sin(t),0),null,null,.8f);
                Require(Vector3.Distance(head,r.head.position)<.0001f,"head drift");
                var hip=r.leftThigh.position;
                var axis=Quaternion.Euler(-35*Mathf.Sin(t),0,0)*Vector3.down;
                var foot=hip+axis*(body.LegLength+cm*.01f)*(.74f+.24f*Mathf.Cos(t));
                var front=Quaternion.FromToRotation(Vector3.down,axis)*Vector3.forward;
                var raw=hip+axis*.35f+front*(.08f+.12f*Mathf.Sin(t))+Vector3.right*.12f*Mathf.Cos(t);
                Quaternion mount=Quaternion.Euler(140,91,19);
                var sensor=Quaternion.AngleAxis(37*Mathf.Sin(t),axis)*mount;
                body.Leg(0,foot,Quaternion.identity,Quaternion.identity,mode%2==1?raw:(Vector3?)null,
                    mode>=2?sensor*Quaternion.Inverse(mount):(Quaternion?)null,.85f,cm*.01f,dt);
                var direction=Vector3.ProjectOnPlane(r.leftCalf.position-hip,axis).normalized;
                minForward=Mathf.Min(minForward,Vector3.Dot(front,direction));
                float angle=Vector3.SignedAngle(front,direction,axis);
                if(j>0)maxStep=Mathf.Max(maxStep,Mathf.Abs(angle-prev));
                prev=angle;
                maxKnee=Mathf.Max(maxKnee,Vector3.Distance(foot,r.leftFoot.position));
                for(int side=0;side<2;side++)
                {
                    var start=side==0?r.leftUpperArm:r.rightUpperArm;
                    var wrist=side==0?r.leftHand:r.rightHand;
                    var elbow=side==0?r.leftForearm:r.rightForearm;
                    float length=body.ArmLength(side)*body.ArmScale(side,1,cm);
                    var target=start.position+new Vector3(side==0?-1:1,Mathf.Sin(t),Mathf.Cos(t)).normalized*length*(1+.39f*Mathf.Sin(t));
                    body.Arm(side,target,Quaternion.identity,Quaternion.identity,body.ArmScale(side,1,cm),mode>1,dt,false);
                    float error=Vector3.Distance(wrist.position,target)-Mathf.Max(0,Vector3.Distance(start.position,target)-length*1.2f);
                    maxReach=Mathf.Max(maxReach,Mathf.Abs(error));
                    Require(Vector3.Distance(wrist.position,elbow.position)+Vector3.Distance(elbow.position,start.position)<=1.2f*length+.0001f,"stretch");
                }
                body.Restore();
                Require(Vector3.Distance(ankle,r.leftFoot.position)<.0001f && Vector3.Distance(hand,r.leftHand.position)<.0001f,"restore");
            }
        }
        Debug.Log($"BODY {r.leftCalf.name} frames={frames} worst wrist={maxReach:F7} ankle={maxKnee:F7} minForward={minForward:F3} maxStep={maxStep:F3}");
        Require(maxReach<.0001f && maxKnee<.0001f && minForward>.35f && maxStep<5.1f,"body motion");
        Object.DestroyImmediate(o);
    }
}
