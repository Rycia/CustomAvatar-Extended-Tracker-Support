using System;
using System.Linq;
using UnityEngine;
using RootMotion.FinalIK;
using Rycia.ExtendedTracking;

// Synthetic rig with known hip offset and segment lengths in metres.
// Run with -executeMethod MotionTests.Run in the Unity test project.
public static class MotionTests
{
    static Transform Bone(Transform parent,float x,float y,float z)
    {
        var bone=new GameObject("Test joint").transform;
        bone.SetParent(parent,false);
        bone.localPosition=new Vector3(x,y,z);
        return bone;
    }

    static void Check(bool valid,string message)
    {
        if (!valid) throw new Exception(message);
    }

    public static void Run()
    {
        var r=new VRIK.References {root=new GameObject("Motion tests").transform};
        var mesh=new Mesh();
        try
        {
            var offset=Quaternion.Euler(5,-9,4);
            r.pelvis=Bone(r.root,0,.9f,0);
            r.spine=Bone(r.pelvis,0,.15f,0);
            r.head=Bone(r.spine,0,.5f,0);
            r.leftUpperArm=Bone(r.spine,-.17f,.3f,0);
            r.rightUpperArm=Bone(r.spine,.17f,.3f,0);
            r.leftForearm=Bone(r.leftUpperArm,-.27f,0,0);
            r.rightForearm=Bone(r.rightUpperArm,.27f,0,0);
            r.leftHand=Bone(r.leftForearm,-.24f,0,0);
            r.rightHand=Bone(r.rightForearm,.24f,0,0);
            r.leftThigh=Bone(r.pelvis,-.1f,0,0);
            r.leftCalf=Bone(r.leftThigh,0,-.42f,0);
            r.leftFoot=Bone(r.leftCalf,0,-.40f,0);
            r.rightThigh=Bone(r.pelvis,.1f,0,0);
            r.rightCalf=Bone(r.rightThigh,0,-.42f,0);
            r.rightFoot=Bone(r.rightCalf,0,-.40f,0);
            var skin=r.root.gameObject.AddComponent<SkinnedMeshRenderer>();
            r.leftToes=Bone(r.leftFoot,0,.0835f,0);
            r.rightToes=Bone(r.rightFoot,0,.0835f,0);
            var joints=new[]{r.head,r.pelvis,r.leftThigh,r.leftCalf,r.leftFoot,r.rightThigh,r.rightCalf,r.rightFoot,
                r.leftUpperArm,r.leftForearm,r.leftHand,r.rightUpperArm,r.rightForearm,r.rightHand};
            mesh.bindposes=joints.Select(j=>j.worldToLocalMatrix).ToArray();
            skin.bones=joints;
            skin.sharedMesh=mesh;
            SmoothTwist(r);
            WeightAndTwist(r);
            SaberMoves(r);
            Recovery();
            StandingNeck(r);
            Standing(r);
            ElbowTaper(r);
            Elbows(r);
            r.leftThigh.localPosition=Quaternion.Inverse(offset)*r.leftThigh.localPosition;
            r.rightThigh.localPosition=Quaternion.Inverse(offset)*r.rightThigh.localPosition;
            Sweep(r,new Body(r,null),offset);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(r.root.gameObject);
            UnityEngine.Object.DestroyImmediate(mesh);
        }
    }

    static void SmoothTwist(VRIK.References rig)
    {
        var r=new VRIK.References {root=rig.root};
        r.pelvis=Bone(r.root,0,.9f,0);
        r.leftThigh=Bone(r.pelvis,-.1f,0,0);
        r.rightThigh=Bone(r.pelvis,.1f,0,0);
        r.leftCalf=Bone(r.leftThigh,0,-.42f,0);
        r.rightCalf=Bone(r.rightThigh,0,-.42f,0);
        r.leftFoot=Bone(r.leftCalf,0,-.40f,0);
        r.rightFoot=Bone(r.rightCalf,0,-.40f,0);
        r.spine=Bone(r.pelvis,0,.15f,0);
        r.chest=Bone(r.spine,0,.3f,0);
        r.neck=Bone(r.chest,0,.1f,0);
        r.head=Bone(r.neck,0,.1f,0);
        r.leftUpperArm=Bone(r.chest,-.17f,0,0);
        r.rightUpperArm=Bone(r.chest,.17f,0,0);
        var body=new Body(r,null);
        body.ReadStandingPose(r.root,r.pelvis,r.spine,r.chest,null,r.neck,r.head);
        var stance=new StandingLegs();
        foreach(float scale in new[]{.8775f,1f,1.35f})
        foreach(int hz in new[]{72,90,120,144})
        {
            r.root.localScale=Vector3.one*scale;
            float dt=1f/hz;
            float min=90,max=0,peak=0,worst=0;
            float last=0,velocity=0;
            stance.Reset();
            for(int i=0;i<6*hz;i++)
            {
                float t=i*dt;
                float yaw=t<3 ? 62 : 62*Mathf.Cos((t-3)*Mathf.PI);
                var frame=Quaternion.Euler(0,yaw,0);
                var eyes=new Vector3(t<3?0:(t<4?.24f:.46f)*Mathf.Sin((t-3)*Mathf.PI),1.62f,0)*scale;
                // One frame of 8 mm grip noise every fifth of a second.
                float width=.20f+(i%(hz/5)==0?.008f:0);
                var left=eyes+frame*new Vector3(-width,-.48f,.28f)*scale;
                var right=eyes+frame*new Vector3(width,-.48f,.28f)*scale;
                stance.Update(eyes,Quaternion.identity,1.62f*scale,.82f*scale,.1f*scale,.08f*scale,0,dt,left,right);
                body.Snapshot();
                body.Stand(stance.Hips.position,stance.Hips.rotation,false,stance.Torso,stance.CounterRoll,scale,eyes-Vector3.up*(.07f*scale),stance.Heading);
                float angle=Quaternion.Angle(Quaternion.identity,stance.Torso);
                if(t>1 && t<3)
                {
                    min=Math.Min(min,angle);
                    max=Math.Max(max,angle);
                }
                peak=Math.Max(peak,Math.Abs(Vector3.Distance(r.pelvis.position,r.spine.position)/(.15f*scale)-1));
                worst=Math.Max(worst,Math.Abs(Vector3.Distance(r.spine.position,r.chest.position)/(.30f*scale)-1));
                float signed=Vector3.SignedAngle(Vector3.forward,stance.Torso*Vector3.forward,Vector3.up);
                velocity=Math.Max(velocity,Mathf.Abs(signed-last)*hz);
                last=signed;
                for(int j=0;j<2;j++)
                {
                    var plant=stance.Foot(j).position+Vector3.up*(.08f*scale);
                    body.Leg(j,plant,Quaternion.identity,stance.Heading,null,null,0,0,dt,planted:true);
                    var foot=j==0?r.leftFoot:r.rightFoot;
                    float gap=foot.position.y-plant.y;
                    var pitch=StandingLegs.ToePitch(gap,.08f*scale,.15f*scale,out _);
                    var toe=foot.position+pitch*new Vector3(0,-.08f*scale,.15f*scale);
                    Check(Math.Abs(toe.y)<.0001f,"lost toe contact in deep lean");
                    if(t<4) Check(Vector3.Distance(foot.position,plant)<.0001f,"foot lifted during small shift");
                }
                body.Restore();
            }
            Check(min>50 && max-min<1 && velocity<320,"rough twist handoff");
            Check(peak<.001f && worst<.001f,"dynamic spine stretch");
        }
        r.root.localScale=Vector3.one;
    }

    static void WeightAndTwist(VRIK.References rig)
    {
        var r=new VRIK.References {root=rig.root};
        r.pelvis=Bone(r.root,0,.9f,0);
        r.leftThigh=Bone(r.pelvis,-.1f,0,0);
        r.rightThigh=Bone(r.pelvis,.1f,0,0);
        r.spine=Bone(r.pelvis,0,.15f,0);
        r.chest=Bone(r.spine,0,.3f,0);
        r.neck=Bone(r.chest,0,.1f,0);
        r.head=Bone(r.neck,0,.1f,0);
        r.leftUpperArm=Bone(r.chest,-.17f,0,0);
        r.rightUpperArm=Bone(r.chest,.17f,0,0);
        r.leftForearm=Bone(r.leftUpperArm,-.27f,0,0);
        r.rightForearm=Bone(r.rightUpperArm,.27f,0,0);
        r.leftHand=Bone(r.leftForearm,-.24f,0,0);
        r.rightHand=Bone(r.rightForearm,.24f,0,0);
        var body=new Body(r,null);
        body.ReadStandingPose(r.root,r.pelvis,r.spine,r.chest,null,r.neck,r.head);
        var stance=new StandingLegs();
        foreach(int hz in new[]{72,90,120,144})
        {
            float dt=1f/hz;
            var eyes=Vector3.up*1.62f;
            foreach(float strength in new[]{0f,50f,100f})
            foreach(int sign in new[]{-1,1})
            {
                stance.Reset();
                for(int i=0;i<hz;i++)
                {
                    var shift=Vector3.right*(sign*.22f*Mathf.Clamp01(i*dt*2));
                    stance.Update(eyes+shift,Quaternion.identity,1.62f,.82f,.10f,.08f,0,dt,hipShift:strength);
                    Check(stance.Foot(0).position.y==0 && stance.Foot(1).position.y==0,"weight shift lifted a foot");
                }
                float tilt=Vector3.SignedAngle(Vector3.right,stance.Hips.rotation*Vector3.right,Vector3.forward);
                Check(Mathf.Abs(tilt-sign*strength*.0555f)<.15f,"hip slider");
            }
            foreach(float scale in new[]{.7f,.8775f,1f,1.35f})
            {
                stance.Reset();
                float previous=0;
                for(int i=0;i<=2*hz;i++)
                {
                    float rise=.3f*(1-Mathf.Abs(1-i*dt));
                    stance.Update((eyes+Vector3.up*rise)*scale,Quaternion.identity,1.62f*scale,.82f*scale,.1f*scale,
                        .08f*scale,0,dt,toeReach:.15f*scale);
                    var foot=stance.Foot(0);
                    var toe=foot.position+Vector3.up*(.08f*scale)+foot.rotation*(new Vector3(0,-.08f,.15f)*scale);
                    float angle=Vector3.SignedAngle(Vector3.forward,foot.rotation*Vector3.forward,Vector3.right);
                    if(stance.Lift<.055f*scale)
                        Check(Mathf.Abs(toe.y)<.0001f && Mathf.Abs(toe.z-.15f*scale)<.0001f,"slipping tiptoe");
                    Check(toe.y>-.0001f && Mathf.Abs(angle-previous)*hz<320,"toe clipping or snap");
                    if(i==hz) Check(angle>35 && angle<43 && toe.y>.1f*scale,"airborne point");
                    if(i==2*hz) Check(angle<.1f,"toe stayed curled");
                    previous=angle;
                }
            }
            foreach(float rate in new[]{.4f,.7f})
            {
                stance.Reset();
                var oldL=Vector3.zero;
                var oldR=Vector3.zero;
                float maxError=0,maxStep=0,minOut=1;
                for(int i=0;i<6*hz;i++)
                {
                    float yaw=75*Mathf.Sin(2*Mathf.PI*rate*i*dt);
                    var frame=Quaternion.Euler(0,yaw,0);
                    var left=eyes+frame*new Vector3(-.20f,-.48f,.28f);
                    var right=eyes+frame*new Vector3(.20f,-.48f,.28f);
                    stance.Update(eyes,Quaternion.identity,1.62f,.82f,.1f,.08f,0,dt,left,right);
                    body.Snapshot();
                    body.Stand(stance.Hips.position,stance.Hips.rotation,false,stance.Torso,stance.CounterRoll,1,null,stance.Heading);
                    for(int j=0;j<2;j++)
                    {
                        var target=j==0?left:right;
                        var hand=j==0?r.leftHand:r.rightHand;
                        var elbow=j==0?r.leftForearm:r.rightForearm;
                        body.Arm(j,target,frame,r.chest.rotation,1,false,dt,true,null,null,0,0,Vector3.zero);
                        Check(Vector3.Distance(hand.position,target)<.0001f,"twist lost grip");
                        if(i>hz/2)
                        {
                            float outside=Vector3.Dot(elbow.position-r.chest.position,r.chest.rotation*Vector3.right);
                            minOut=Math.Min(minOut,(j==0?-1:1)*outside);
                            maxStep=Mathf.Max(maxStep,Vector3.Distance(elbow.position,j==0?oldL:oldR)*hz);
                            if(Mathf.Abs(yaw)>70)
                            {
                                maxError=Mathf.Max(maxError,Quaternion.Angle(r.chest.rotation,frame));
                                float lumbar=Quaternion.Angle(r.spine.rotation,Quaternion.identity);
                                Check(lumbar>10 && lumbar<48,"twist not shared");
                            }
                        }
                    }
                    Check(Quaternion.Angle(stance.Hips.rotation,Quaternion.identity)<.1f &&
                          Quaternion.Angle(r.head.rotation,Quaternion.identity)<.1f,"twist steered head or hips");
                    oldL=r.leftForearm.position;
                    oldR=r.rightForearm.position;
                    body.Restore();
                }
                Check(maxError<22 && maxStep<4 && minOut>.08f,"twist elbow fold");
            }
        }
    }

    static void SaberMoves(VRIK.References r)
    {
        var original=r.head;
        r.chest=Bone(r.spine,0,.26f,0);
        r.neck=Bone(r.chest,0,.13f,0);
        r.head=Bone(r.neck,0,.11f,0);
        var body=new Body(r,null);
        body.ReadStandingPose(r.root,r.pelvis,r.spine,r.chest,null,r.neck,r.head);
        var stance=new StandingLegs();
        foreach(int hz in new[]{72,90,120,144})
        foreach(string move in new[]{"slashes","cross","windmills","overhead","one hand","double","glance","turn","lean","jump","drag","combo","stride","backstep"})
        {
            stance.Reset();
            var last=Quaternion.identity;
            float high=0,low=0,weight=0;
            for(int i=0;i<4*hz;i++)
            {
                float t=(float)i/hz;
                float u=Mathf.Clamp01(t-.6f);
                float wave=Mathf.Sin(4*Mathf.PI*t);
                float other=Mathf.Cos(4*Mathf.PI*t);
                float side=move=="combo" ? .32f*Mathf.Sin(4*t) : move=="lean" ? .68f*Mathf.Sin(2.4f*t) : 0;
                float yaw=move=="glance" ? 48*u : move=="turn" ? 90*u : 0;
                var gaze=Quaternion.Euler(0,yaw,0);
                float z=move=="stride" ? .41f*u : move=="backstep" ? -.41f*u : 0;
                float rise=move=="combo" ? -.47f*Mathf.Max(0,Mathf.Sin(5*t)) : move=="jump" ? .32f*Mathf.Max(0,Mathf.Sin(5*t)) :
                    move=="drag" ? .6f*Mathf.Clamp01(2*t-1)*Mathf.Clamp01(6-2*t) : .012f*wave;
                var eyes=new Vector3(side,1.62f+rise,z);
                var left=new Vector3(-.23f,-.48f,.24f);
                var right=new Vector3(.23f,-.48f,.24f);
                if(t>.6f)
                {
                    switch(move)
                    {
                        case "combo":
                        case "slashes": left+=new Vector3(.38f,.44f,0)*wave; right-=new Vector3(-.38f,.44f,0)*wave; break;
                        case "cross": left+=Vector3.right*(.5f*wave); right-=Vector3.right*(.5f*wave); break;
                        case "windmills": left+=new Vector3(.3f*wave,.58f*other,0); right+=new Vector3(.3f*other,.58f*wave,0); break;
                        case "overhead": left+=Vector3.up*(.57f+.35f*wave); right+=Vector3.up*(.57f-.35f*wave); break;
                        case "one hand": right+=new Vector3(.4f*wave,.35f*other,.15f*wave); break;
                        case "double": left+=Vector3.right*(.44f*wave); right+=Vector3.right*(.44f*wave); break;
                        case "glance": if(t>2){left+=Vector3.right*(.4f*wave);right+=Vector3.up*(.45f*wave);} break;
                        case "turn": left=gaze*left; right=gaze*right; break;
                    }
                }
                stance.Update(eyes,gaze,1.62f,.82f,.1f,.08f,0,1f/hz,eyes+left,eyes+right,.15f);
                var a=stance.Foot(0);
                var b=stance.Foot(1);
                var hips=stance.Hips;
                if(move=="jump" || move=="drag")
                {
                    if(rise>.08f) Check(Mathf.Abs(stance.Lift-rise)<.0001f,"missed jump");
                    Check(Mathf.Abs(a.position.y-stance.Lift)<.0001f && Mathf.Abs(b.position.y-stance.Lift)<.0001f,"split jump");
                    Check(Mathf.Abs(hips.position.y-stance.Lift-.89672f)<.001f,"hips left behind");
                }
                else Check(stance.Lift==0,"false jump");
                if(move=="stride" || move=="backstep")
                {
                    foreach(var foot in new[]{a,b})
                    {
                        float slope=(foot.rotation*Vector3.forward).y;
                        high=Mathf.Max(high,slope);
                        low=Math.Min(low,slope);
                        foreach(float tip in new[]{.15f,-.0615f})
                            Check(foot.position.y+.08f+(foot.rotation*new Vector3(0,-.08f,tip)).y>=-.0001f,"sole through floor");
                    }
                    if(a.position.y==0 && b.position.y==0) weight=Mathf.Max(weight,Mathf.Abs(hips.position.x));
                }
                else if(move=="glance")
                {
                    Check(Quaternion.Angle(hips.rotation,Quaternion.identity)<15,"head glance turned hips");
                    Check(a.position.y==0 && b.position.y==0,"glance step");
                }
                else if(move=="turn")
                {
                    if(t>2.2f) Check(Quaternion.Angle(hips.rotation,gaze)<2,"coordinated turn ignored");
                }
                else if(move!="lean" && move!="combo")
                {
                    Check(Quaternion.Angle(hips.rotation,Quaternion.identity)<.1f,"saber steered hips");
                    Check(Mathf.Abs(a.position.x+.1271f)<.0001f && Mathf.Abs(b.position.x-.1271f)<.0001f,"saber moved feet");
                }

                // Inject a bad upstream bend and reach twist. The authored
                // trunk must follow the head target even during recovery.
                body.Snapshot();
                r.spine.rotation=Quaternion.Euler(Mathf.Abs(side)>.46f ? 102 : 0,wave*65,0);
                var head=eyes-Vector3.up*.07f;
                body.Stand(hips.position,hips.rotation,false,stance.Torso,stance.CounterRoll,1,head);
                Check(Vector3.Distance(head,r.head.position)<.0001f,"head target");
                Check(Mathf.Abs(Vector3.Distance(r.chest.position,head)-.24f)<.0001f,"neck length");
                Check(Vector3.Dot(r.chest.rotation*Vector3.up,Vector3.up)>.79f,"torso folded");
                Check(Quaternion.Angle(last,r.chest.rotation)*hz<330,"chest snapped");
                if(move!="combo" && move!="turn" && move!="glance" && move!="lean" && move!="stride" && move!="backstep")
                    Check(Quaternion.Angle(r.chest.rotation,Quaternion.identity)<.1f,"saber steered chest");
                for(int j=0;j<2;j++)
                {
                    var wrist=j==0?r.leftHand:r.rightHand;
                    var shoulder=j==0?r.leftUpperArm:r.rightUpperArm;
                    var grip=eyes+(j==0?left:right);
                    var turn=Quaternion.Euler(wave*80,other*55,wave*130);
                    bool reachable=Vector3.Distance(shoulder.position,grip)<.60f;
                    body.Arm(j,grip,turn,r.chest.rotation,1,false,1f/hz,true,null,null,0,0,Vector3.zero);
                    if(reachable) Check(Vector3.Distance(wrist.position,grip)<.0001f,"missed reachable hand");
                    Check(Quaternion.Angle(wrist.rotation,turn)<.1f,"hand roll clamped");
                }
                last=r.chest.rotation;
                body.Restore();
            }
            if(move=="stride" || move=="backstep")
                Check(high>.08f && low<-.08f && weight>.002f,"missing roll or weight transfer");
        }
        r.head=original;
        r.neck=r.chest=null;
    }

    static void Recovery()
    {
        foreach(int hz in new[]{72,90,120,144})
        foreach(float scale in new[]{.7f,.8775f,1f,1.35f})
        {
            var stance=new StandingLegs();
            float dt=1f/hz;
            float length=.84f*scale;
            float width=length*.155f;
            float previous=10;
            foreach(float distance in new[]{.08f,.22f,.40f,.65f})
            {
                stance.Reset();
                float first=-1;
                for(int i=0;i<hz*7;i++)
                {
                    float t=i*dt;
                    float x=distance*scale*Mathf.Clamp01(t/.4f);
                    stance.Update(new Vector3(x,1.6f*scale,0),Quaternion.identity,1.6f*scale,length,.1f*scale,.08f*scale,0,dt);
                    var l=stance.Foot(0).position;
                    var r=stance.Foot(1).position;
                    Check(l.y*r.y==0 && r.x-l.x>=2*width-.0001f,"feet crossed during recovery");
                    if(first<0 && r.y>0)
                    {
                        first=t;
                        Check(Mathf.Abs(l.x+width)<.0001f,"wrong lead foot");
                    }
                }
                Check(first>0 && first<previous,"lean response did not accelerate");
                previous=first;
                Check(Mathf.Abs(stance.Hips.position.x-distance*scale)<.001f,"residual lean");
                Check(Mathf.Abs(stance.Foot(0).position.x+width-distance*scale)<.001f,"missed trailing foot");
            }
            stance.Reset();
            for(int i=0;i<hz*8;i++)
            {
                float x=.31f*scale*Mathf.Sin(i*dt*2*Mathf.PI);
                stance.Update(new Vector3(x,1.6f*scale,0),Quaternion.identity,1.6f*scale,length,.1f*scale,.08f*scale,0,dt);
                Check(Mathf.Abs(stance.Foot(1).position.x-width)<.0001f,"chasing alternating dodges");
            }
            // A silent space jump should plant both feet immediately, even
            // on a low headset. The vertical squat must survive the reset.
            stance.Update(new Vector3(.32f,1.2f*scale,0),Quaternion.identity,1.6f*scale,length,.1f*scale,.08f*scale,0,dt);
            Check(Mathf.Abs(stance.Hips.position.x-.32f)<.0001f && stance.Drop>.25f,"space jump");
            stance.Reset();
            foreach(float rate in new[]{15f,-25f,120f,-120f})
            {
                stance.Reset();
                for(int i=0;i<4*hz;i++)
                {
                    var before=stance.Hips.rotation;
                    var look=Quaternion.Euler(0,rate*i*dt,0);
                    stance.Update(Vector3.up*(1.6f*scale),look,1.6f*scale,length,.1f*scale,.08f*scale,0,dt);
                    if(i<hz) continue;
                    float speed=Vector3.SignedAngle(before*Vector3.forward,stance.Hips.rotation*Vector3.forward,Vector3.up)/dt;
                    Check(speed/rate>.85f && speed/rate<1.15f,"stutter during steady turn");
                }
            }
        }
    }

    static void StandingNeck(VRIK.References r)
    {
        var originalHead=r.head;
        r.chest=Bone(r.spine,0,.26f,0);
        r.neck=Bone(r.chest,0,.13f,0);
        r.head=Bone(r.neck,0,.11f,0);
        var body=new Body(r,null);
        body.ReadStandingPose(r.root,r.pelvis,r.spine,r.chest,null,r.neck,r.head);
        foreach(float scale in new[]{.7f,.8775f,1f,1.35f})
        {
            r.root.localScale=new Vector3(scale,scale,scale);
            var stance=new StandingLegs();
            float height=r.root.TransformPoint(new Vector3(0,1.62f,0)).y;
            float ankle=height-1.54f*r.root.lossyScale.y;
            Check(Mathf.Abs(ankle-.08f*scale)<.0001f,"ankle scaled twice");
            for(int i=0;i<180;i++)
            {
                float drop=.5f*i/180;
                var eyes=new Vector3(.2f*drop,1.62f-drop,0)*scale;
                stance.Update(eyes,Quaternion.identity,height,body.LegLength,body.HipWidth,ankle,0,1f/90);
                body.Snapshot();
                r.pelvis.position=eyes-Vector3.up*(.72f*scale);
                var before=r.head.position;
                body.Stand(stance.Hips.position,stance.Hips.rotation,false,stance.Torso,stance.CounterRoll,scale,before);
                Check(Vector3.Distance(r.head.position,before)<.0001f,"scaled head drift");
                Check(Mathf.Abs(Vector3.Distance(r.chest.position,r.head.position)-.24f*scale)<.0001f,"chest compression");
                Check(Mathf.Abs(Vector3.Distance(r.neck.position,r.head.position)-.11f*scale)<.0001f,"neck compression");
                body.Restore();
            }
        }
        r.root.localScale=Vector3.one;
        r.head=originalHead;
        r.chest=r.neck=null;
    }

    static void Standing(VRIK.References r)
    {
        var body=new Body(r,null);
        var stance=new StandingLegs();
        foreach(int hz in new[]{72,90,120,144})
        foreach(int sign in new[]{-1,1})
        foreach(float extra in new[]{-.10f,0,.10f})
        {
            stance.Reset();
            var last=Vector3.zero;
            float peak=0;
            for(int i=0;i<=hz*10;i++)
            {
                float t=(float)i/hz;
                // Glance, dodge and duck, turn in both directions, then sidestep.
                float sway=t<2 ? .32f*Mathf.Sin(t*Mathf.PI) : t<8 ? 0 : .72f*sign*Mathf.Clamp01(t-8);
                float drop=t<4 ? .5f*Mathf.Sin(t*Mathf.PI*.5f) : t<6 ? .26f*Mathf.Sin((t-4)*Mathf.PI*.5f) : 0;
                drop=Mathf.Max(0,drop);
                float yaw=sign*(t<2 ? 25*Mathf.Sin(t*Mathf.PI) : t<4 ? 0 :
                    t<6.5f ? 180*Mathf.Clamp01(t-4) : 180+180*Mathf.Clamp01(t-6.5f));
                var eyes=new Vector3(sway,1.62f-drop,0);
                var gaze=Quaternion.Euler(t>2 && t<3 ? 89 : 0,yaw,0);
                stance.Update(eyes,gaze,1.62f,.82f+extra,.10f,.08f,0,1f/hz);
                var l=stance.Foot(0);
                var a=stance.Foot(1);
                var hips=stance.Hips;
                var right=hips.rotation*Vector3.right;
                var forward=hips.rotation*Vector3.forward;
                Check(l.position.y*a.position.y==0,"both feet lifted");
                Check(Vector3.Dot(a.position-l.position,right)>.15f,"feet crossed");
                if(t<4)
                {
                    Check(Vector3.Distance(l.position,Vector3.right*(-.155f*(.82f+extra)))<.0001f,"left skate");
                    Check(Vector3.Distance(a.position,Vector3.right*(.155f*(.82f+extra)))<.0001f,"right skate");
                }
                if(i>0) Check(Vector3.Distance(last,l.position)*hz<3.5f,"step discontinuity");
                last=l.position;
                if(i==hz) Check(hips.position.z<-.15f,"squat setback");
                if(i==hz*6) Check(Vector3.Dot(forward,Vector3.forward)<-.98f,"missed half-turn");
                if(i==hz*8) Check(Vector3.Dot(forward,Vector3.forward)>.98f,"missed full turn");
                if(i==hz*10) Check(hips.position.x*sign>.35f,"sidestep");
                body.Snapshot();
                r.pelvis.position=eyes-Vector3.up*.72f;
                r.pelvis.rotation=gaze;
                r.head.position=eyes-Vector3.up*.07f;
                var head=new Pose(r.head.position,r.head.rotation);
                body.Stand(hips.position,hips.rotation,false);
                Check(Vector3.Distance(r.head.position,head.position)<.0001f &&
                    Quaternion.Angle(head.rotation,r.head.rotation)<.1f,"head moved");
                for(int side=0;side<2;side++)
                {
                    var plant=stance.Foot(side);
                    var foot=plant.position+Vector3.up*.08f;
                    body.Leg(side,foot,plant.rotation,hips.rotation,null,null,0,extra,1f/hz);
                    body.TrackedFoot(side,plant.rotation,Quaternion.identity);
                    var start=(side==0?r.leftThigh:r.rightThigh).position;
                    var knee=(side==0?r.leftCalf:r.rightCalf).position;
                    var ankle=side==0?r.leftFoot:r.rightFoot;
                    Check(Vector3.Distance(ankle.position,foot)<.0001f,"missed plant");
                    Check(Quaternion.Angle(ankle.rotation,plant.rotation)<.1f,"foot roll");
                    var bend=Vector3.ProjectOnPlane(knee-start,foot-start);
                    Check(Vector3.Dot(bend,forward)>0,"reverse knee");
                    if(t<4)
                    {
                        peak=Mathf.Max(peak,Mathf.Abs(Vector3.Dot(bend,right)));
                        if(i==hz) Check(Vector3.Dot(bend,forward)>.23f,"shallow squat");
                    }
                }
                body.Restore();
            }
            Check(peak<.045f,"bowlegged");
            stance.Reset();
            for(int i=0;i<=2*hz;i++)
            {
                var gaze=Quaternion.Euler(0,sign*360*Mathf.Clamp01((float)i/hz),0);
                stance.Update(Vector3.up*1.62f,gaze,1.62f,.82f+extra,.1f,.08f,0,1f/hz);
                Check(Quaternion.Angle(stance.Hips.rotation,gaze)<65,"hips lagged in spin");
            }
            Check(Quaternion.Angle(stance.Hips.rotation,Quaternion.identity)<9,"missed spin");
            // Reacquire after tracking with a different position and heading.
            stance.Reset();
            stance.Update(new Vector3(.4f,1.62f,0),Quaternion.Euler(0,90,0),1.62f,.82f,.1f,.08f,0,1f/hz);
            Check(Mathf.Abs(stance.Hips.position.x-.4f)<.001f && stance.Drop==0,"stale stance");
        }
    }

    // Compare the bend through the A, T and Y regions in torso space.
    // A fully extended T-pose must retain the avatar's rear-facing hinge.
    static void ElbowTaper(VRIK.References r)
    {
        foreach(int side in new[]{0,1})
        foreach(int hz in new[]{72,90,120,144})
        {
            float sign=side==0?-1:1;
            var body=new Body(r,null);
            var shoulder=side==0?r.leftUpperArm:r.rightUpperArm;
            var elbow=side==0?r.leftForearm:r.rightForearm;
            var hand=side==0?r.leftHand:r.rightHand;
            var previous=Vector3.zero;
            for(int i=-hz;i<=4*hz;i++)
            {
                float phase=Mathf.Max(0,i)*Mathf.PI/hz;
                float tilt=-45*Mathf.Cos(phase);
                var torso=Quaternion.Euler(45,90,36);
                r.pelvis.rotation=torso;
                var axis=Quaternion.AngleAxis(sign*tilt,Vector3.forward)*(Vector3.right*sign);
                var wrist=shoulder.position+torso*axis*.3774f;
                var turn=torso*Quaternion.Euler(0,-90*sign,0);
                body.Snapshot();
                body.Arm(side,wrist,turn,torso,1,false,1f/hz,true,null,null,.9f,0,Vector3.zero);
                var local=Quaternion.Inverse(torso)*(elbow.position-shoulder.position);
                var pole=Vector3.ProjectOnPlane(local,axis).normalized;
                if(i>=0)
                {
                    Check(pole.y<-.07f && pole.z<-.65f,"A/Y bend direction");
                    Check(Vector3.Distance(previous,local)<.015f,"A/Y taper jumped");
                    Check(Vector3.Distance(hand.position,wrist)<.0001f,"A/Y wrist drift");
                    Check(Quaternion.Angle(hand.rotation,turn)<.1f,"A/Y hand rotation");
                }
                previous=local;
                body.Restore();
            }
            r.pelvis.rotation=Quaternion.identity;
            for(int i=0;i<2*hz;i++)
            {
                bool extended=i>=hz;
                var delta=extended ? Vector3.right*(sign*.51f) : Vector3.forward*.36f;
                body.Snapshot();
                body.Arm(side,shoulder.position+delta,Quaternion.Euler(0,-90*sign,0),
                    Quaternion.identity,1,false,1f/hz,true,null,null,.9f,0,Vector3.zero);
                if(i==hz-1) Check((elbow.position-shoulder.position).y<-.145f,"forward bend too high");
                if(i==2*hz-1) Check(Vector3.Dot(shoulder.rotation*Vector3.forward,Vector3.forward)>.999f,"T-pose hinge");
                body.Restore();
            }
        }
    }

    static void Elbows(VRIK.References r)
    {
        foreach(int hz in new[]{72,90,120,144})
        foreach(int side in new[]{0,1})
        foreach(string mode in new[]{"cross","behind","roll","handoff","circle","swing"})
        {
            var body=new Body(r,null);
            var upper=side==0?r.leftUpperArm:r.rightUpperArm;
            var elbow=side==0?r.leftForearm:r.rightForearm;
            var hand=side==0?r.leftHand:r.rightHand;
            float sign=side==0?-1:1;
            var offset=new Vector3(sign*.024f,.05f,-.03f);
            var previous=Quaternion.identity;
            for(int i=0;i<4*hz;i++)
            {
                float phase=Mathf.PI*i/hz,a=Mathf.Sin(phase),b=Mathf.Cos(phase);
                var torso=Quaternion.Euler(90*a,35*b,50*b);
                r.pelvis.rotation=torso;
                var reach=new Vector3(-.08f*sign,-.095f,.31f);
                if(mode=="cross") reach=new Vector3(-sign*(.275f+.1f*b),-.085f+.13f*a,.115f+.08f*b);
                if(mode=="behind") reach=new Vector3(sign*(-.10f+.105f*a),.14f+.09f*b,-.14f);
                if(mode=="circle") reach=new Vector3(sign*.35f*a,.18f*Mathf.Cos(3*phase),.35f*b);
                if(mode=="swing") reach=new Vector3(.19f*sign*Mathf.Sin(3*phase),.28f*Mathf.Cos(3*phase),.255f+.08f*Mathf.Sin(4*phase));
                var rotation=torso*Quaternion.Euler(0,-sign*90,0)*Quaternion.AngleAxis(170*a,Vector3.right);
                var grip=upper.position+torso*reach+rotation*offset;
                Vector3? tracker=null;
                if(mode=="handoff" && (2*i/hz)%2==0)
                    tracker=upper.position+torso*new Vector3(.14f*sign,.11f,.165f);
                body.Snapshot();
                body.Arm(side,grip,rotation,torso,1,false,1f/hz,true,null,tracker,.9f,0,offset);
                Check(Vector3.Distance(hand.position+hand.rotation*offset,grip)<.0001f,"estimated grip");
                Check(Quaternion.Angle(hand.rotation,rotation)<.1f,"estimated hand rotation");
                var local=Quaternion.Inverse(torso)*upper.rotation;
                if(i>hz/3)
                {
                    Check(Quaternion.Angle(previous,local)<18,"elbow snap "+mode);
                    if(mode=="roll") Check(Quaternion.Angle(previous,local)<.2f,"forearm roll leaked into shoulder");
                    var e=Quaternion.Inverse(torso)*(elbow.position-upper.position);
                    if(mode=="cross" || mode=="behind" || mode=="swing")
                    {
                        float x=e.x+sign*.17f,z=1.38f*e.z,y=Mathf.Max(0,e.y+.0255f);
                        Check(x*x+z*z+y*y>.165f*.165f,"rib clearance "+mode);
                    }
                }
                previous=local;
                body.Restore();
            }
            r.pelvis.rotation=Quaternion.identity;
        }
    }

    static void Sweep(VRIK.References r,Body body,Quaternion offset)
    {
        // A rolled belt at rest should recover its lateral alignment in a
        // recline. Keep a real side lean, and preserve flexion on the way up.
        for(int yaw=-180;yaw<180;yaw+=15)
        {
            var flat=Quaternion.Euler(0,yaw,0);
            var recline=flat*Quaternion.Euler(-90,0,0);
            var chest=flat*Quaternion.Euler(-58,0,0);
            var belt=recline*Quaternion.Euler(0,0,32);
            Check(Quaternion.Angle(Body.Reclined(belt,chest),recline)<.1f,"reclined belt roll");
            var standing=flat*Quaternion.Euler(0,0,24);
            Check(Quaternion.Angle(Body.Reclined(standing,flat),standing)<.1f,"standing roll");
            var sidePose=flat*Quaternion.Euler(0,0,90);
            Check(Quaternion.Angle(Body.Reclined(sidePose,sidePose),sidePose)<.1f,"side roll");
            foreach(int side in new[]{0,1})
            for(int lift=0;lift<=130;lift++)
            {
                var hips=Body.Reclined(belt,chest);
                body.Snapshot();
                body.AlignPelvis(hips*offset);
                var thigh=side==0 ? r.leftThigh : r.rightThigh;
                var rotation=hips*Quaternion.Euler(-lift,0,0);
                var sensor=thigh.position+rotation*Vector3.down*.42f;
                var foot=sensor+hips*Vector3.down*.4f;
                body.Leg(side,foot,hips,hips,sensor,rotation,.85f,0,1f/90,hips);
                Check(Quaternion.Angle(r.pelvis.rotation,recline*offset)<.1f,"pelvis rolled on knee lift");
                body.Restore();
            }
        }

        int count=0;
        foreach(var mode in new[]{"back","side","inverted","nap","sitting","dance","saber","cross","rollover","weight"}){
            float avg=0,max=0,hipError=0,minDot=1,maxStep=0,ankleError=0,headError=0;int samples=0;
            foreach(int hz in new[]{72,90,120,144})foreach(int side in new[]{0,1}){
                var thigh=side==0?r.leftThigh:r.rightThigh;var knee=side==0?r.leftCalf:r.rightCalf;var ankle=side==0?r.leftFoot:r.rightFoot;
                var last=Quaternion.identity;var sign=side==0?-1:1;
                for(int i=0;i<4*hz;i++){
                    float t=i*1f/hz, phase=t*Mathf.PI, a=Mathf.Sin(phase), b=Mathf.Cos(phase), fast=Mathf.Sin(phase*2);
                    float pitch=0,yaw=23,roll=0,reach=.68f,raise=0,tilt=0,across=0;
                    switch(mode){
                    case "weight":roll=sign*12*a;across=-sign*.15f*a;reach=.745f+.047f*a;break;
                    case "back":pitch=-90+12*a;tilt=sign*40*a;reach=.54f+.12f*b;break;
                    case "side":roll=sign*90+15*b;raise=20*a;tilt=sign*30;break;
                    case "inverted":pitch=180+15*a;roll=14*b;tilt=sign*25*b;break;
                    case "nap":roll=90+3*a;pitch=-32+2*b;reach=.48f;raise=50;tilt=sign*32;break;
                    case "sitting":pitch=15*b;raise=45+15*a;reach=.54f;tilt=sign*25*a;break;
                    case "dance":yaw=90*t;pitch=20*fast;roll=20*a;reach=.69f+.09f*sign*a;tilt=sign*32*fast;across=.28f*b;break;
                    case "saber":pitch=12*fast;roll=28*b;yaw=55*a;reach=.705f+.08f*fast;tilt=sign*22*a;raise=10+15*b;break;
                    case "cross":across=-sign*(.45f+.38f*b);tilt=-sign*50*a;reach=.58f;break;
                    case "rollover":pitch=-90*t;roll=15*b;tilt=sign*26*a;break;
                    }
                    var pelvis=Quaternion.Euler(pitch,yaw,roll);
                    var hip=r.pelvis.position+pelvis*(Vector3.right*(sign*.1f));
                    var axis=(Quaternion.Euler(-raise,0,0)*Vector3.down+Vector3.right*across).normalized;
                    var pole=Quaternion.AngleAxis(tilt,axis)*Quaternion.FromToRotation(Vector3.down,axis)*Vector3.forward;
                    float along=(reach*reach+.42f*.42f-.4f*.4f)/(2*reach);
                    var foot=hip+pelvis*axis*reach;
                    var expected=hip+pelvis*(axis*along+pole*Mathf.Sqrt(.42f*.42f-along*along));
                    r.pelvis.rotation=pelvis*offset*Quaternion.Euler(12*a,3,-9*b);
                    r.spine.rotation=pelvis;
                    var head=r.head.position;
                    var toes=side==0?r.leftToes:r.rightToes;
                    var rest=Quaternion.Euler(30,0,0);
                    var incoming=rest*Quaternion.Euler(22*a,0,0);
                    toes.localRotation=incoming;
                    body.Snapshot();count++;
                    body.AlignPelvis(pelvis*offset);
                    if(i%59==0) {thigh.rotation=Quaternion.AngleAxis(179,Vector3.up);knee.rotation=thigh.rotation;}
                    var shin=Quaternion.FromToRotation(pelvis*Vector3.down,foot-expected)*pelvis;
                    body.Leg(side,foot,pelvis,pelvis,expected,pelvis,.85f,0,1f/hz,shin);
                    var tracked=mode=="weight" ? Quaternion.identity : pelvis*Quaternion.Euler(70*a,90*b,15*fast);
                    body.TrackedFoot(side,tracked,rest);
                    Check(Quaternion.Angle(ankle.rotation,tracked)<.1f,"foot rotation");
                    Check(Quaternion.Angle(toes.rotation,tracked*rest)<.1f,"toe bend");
                    if(i>hz/2){
                        float error=Vector3.Distance(knee.position,expected)*1000;
                        avg+=error; samples++;max=Math.Max(max,error);
                        hipError=Math.Max(hipError,Quaternion.Angle(r.pelvis.rotation,pelvis*offset));
                        minDot=Math.Min(minDot,Vector3.Dot(thigh.rotation*Vector3.right,knee.rotation*Vector3.right));
                        minDot=Math.Min(minDot,Vector3.Dot(thigh.rotation*Vector3.right,pelvis*Vector3.Cross(pole,axis)));
                        ankleError=Math.Max(ankleError,Vector3.Distance(ankle.position,foot)*1000);
                        headError=Math.Max(headError,Vector3.Distance(head,r.head.position)*1000);
                        maxStep=Math.Max(maxStep,Quaternion.Angle(last,knee.rotation));
                    }
                    last=knee.rotation;body.Restore();
                    Check(Quaternion.Angle(toes.localRotation,incoming)<.1f,"toe restore");
                }
            }
            Debug.Log($"{mode}: knee avg/max {avg/samples:F1}/{max:F1}mm, pelvis {hipError:F2}deg, min hinge {minDot:F2}, step {maxStep:F1}deg, ankle/head {ankleError:F3}/{headError:F3}mm");
            Check(minDot>.92f && hipError<.1f && maxStep<10 && ankleError<.01f && headError<.01f && max<20,"pose");
        }
        Debug.Log($"Motion sweep passed {count} frames");
    }
}
