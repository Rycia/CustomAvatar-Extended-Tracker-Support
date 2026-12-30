using UnityEngine;
using RootMotion.FinalIK;

namespace Rycia.ExtendedTracking
{
    public interface IForearmTwist
    {
        bool Supports(int side);
        void Turn(int side,float degrees);
    }

    // Final pass. Restore the incoming pose before the next IK solve so neither
    // authored proportions nor frame-to-frame stretch accumulate.
    public sealed class Body
    {
        readonly VRIK.References b;
        readonly Transform upper;
        public Transform Upper => upper;
        public IForearmTwist Twist { get; set; }
        readonly Transform[] bones;
        readonly Pose[] saved;
        bool changed;
        readonly ElbowEstimator[] elbows={new ElbowEstimator(),new ElbowEstimator()};
        Vector3 shoulderCenter;
        internal void ResetElbow(int side) => elbows[side].Reset();
        readonly float[] kneeAngle = new float[2], shoulderLift = new float[2], shoulderReach = new float[2];
        readonly float[] kneeRadius=new float[2], elbowAngle=new float[2], armRoll=new float[2];
        readonly Vector3[] upperBack=new Vector3[2], lowerBack=new Vector3[2], handBack=new Vector3[2];
        readonly Vector3[] thighRight=new Vector3[2], calfRight=new Vector3[2];
        readonly Quaternion[] footBind=new Quaternion[2];
        readonly Vector3[] palm = new Vector3[2], handAxis = new Vector3[2];
        readonly float[] lengths = new float[8];
        readonly float scale;
        readonly float eyeHeight,width,hipWidth,footHeight;
        float Ratio => b.root.lossyScale.y/scale;
        public float EyeHeight => eyeHeight*Ratio;
        public float Width => width*Ratio;
        public float HipWidth => hipWidth*Ratio;
        public float FootHeight => footHeight*Ratio;
        public float LegLength => Length(4)+Length(5);
        public float UpperArmLength(int side) => Length(2*side);
        public float ArmLength(int side) => Length(2*side)+Length(2*side+1);
        public float ArmScale(int side,float factor,float cm) =>
            Mathf.Clamp(factor+cm*.01f/Mathf.Max(.1f,ArmLength(side)),.65f,1.45f);
        public float ArmSpan => Length(0)+Length(1)+Length(2)+Length(3)+2*Width;
        float Length(int i) => lengths[i] * b.root.lossyScale.y / scale;

        public Body(VRIK.References refs, Animator animator)
        {
            b = refs;
            if (animator && animator.isHuman)
            {
                upper = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                if (upper == b.chest || !b.chest || (upper && !upper.IsChildOf(b.chest))) upper = null;
                for (int i=0;i<2;i++)
                {
                    var hand = i == 0 ? b.leftHand : b.rightHand;
                    var finger = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                    if (hand && finger && finger.IsChildOf(hand))
                        palm[i] = hand.InverseTransformPoint(finger.position) * .72f;
                }
            }
            bones = new[]{b.pelvis,b.spine,b.chest,upper,b.neck,b.head,b.leftShoulder,b.rightShoulder,
                b.leftUpperArm,b.leftForearm,b.leftHand,b.rightUpperArm,b.rightForearm,b.rightHand,
                b.leftThigh,b.leftCalf,b.leftFoot,b.rightThigh,b.rightCalf,b.rightFoot,b.leftToes,b.rightToes};
            saved = new Pose[bones.Length];
            try { ReadBindAxes(); }
            catch (UnityException e) { Debug.LogWarning("[ExtendedTrackers] Bind pose unavailable: "+e.Message); }
            scale = Mathf.Max(.001f,b.root.lossyScale.y);
            for (int i=0;i<4;i++)
            {
                int j=8+i*3;
                if (!bones[j] || !bones[j+1] || !bones[j+2]) continue;
                lengths[2*i]=Vector3.Distance(bones[j].position,bones[j+1].position);
                lengths[2*i+1]=Vector3.Distance(bones[j+1].position,bones[j+2].position);
            }
            width=Vector3.Distance(b.leftUpperArm.position,b.rightUpperArm.position)*.5f;
            hipWidth=b.leftThigh && b.rightThigh?Vector3.Distance(b.leftThigh.position,b.rightThigh.position)*.5f:.095f;
            footHeight=b.leftFoot?Mathf.Clamp(b.leftFoot.position.y-b.root.position.y,.035f,.16f):.08f;
            eyeHeight=Mathf.Max(.5f,b.head.position.y-b.root.position.y+.075f);
        }

        // In a humanoid rest pose the elbow faces behind the torso. Recover
        // that direction in each bone's own axes, including mirrored imports.
        void ReadBindAxes()
        {
            foreach (var skin in b.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!skin.sharedMesh) continue;
                var joints=skin.bones;
                var bind=skin.sharedMesh.bindposes;
                if (bind.Length!=joints.Length) continue;
                int left=System.Array.IndexOf(joints,b.leftThigh), right=System.Array.IndexOf(joints,b.rightThigh);
                if (left>=0 && right>=0 && b.leftThigh && b.rightThigh)
                {
                    var lateral=bind[right].inverse.MultiplyPoint3x4(Vector3.zero)-bind[left].inverse.MultiplyPoint3x4(Vector3.zero);
                    for (int s=0;s<2;s++)
                    {
                        int t=s==0?left:right;
                        int c=System.Array.IndexOf(joints,bones[15+3*s]), f=System.Array.IndexOf(joints,bones[16+3*s]);
                        if (c<0 || f<0 || !bones[15+3*s] || !bones[16+3*s] || lateral.sqrMagnitude<1e-9f) continue;
                        var down=bind[f].inverse.MultiplyPoint3x4(Vector3.zero)-bind[c].inverse.MultiplyPoint3x4(Vector3.zero);
                        if (Vector3.Cross(down.normalized,lateral.normalized).sqrMagnitude<.5f) continue;
                        thighRight[s]=bind[t].MultiplyVector(lateral).normalized;
                        calfRight[s]=bind[c].MultiplyVector(lateral).normalized;
                        footBind[s]=Quaternion.Inverse(Quaternion.LookRotation(bind[f].MultiplyVector(lateral),bind[f].MultiplyVector(down)));
                    }
                }
                int head=System.Array.IndexOf(joints,b.head), hips=System.Array.IndexOf(joints,b.pelvis);
                if (head<0 || hips<0) continue;
                Vector3 up=bind[head].inverse.MultiplyPoint3x4(Vector3.zero)-bind[hips].inverse.MultiplyPoint3x4(Vector3.zero);
                for (int side=0;side<2;side++)
                {
                    if (lowerBack[side].sqrMagnitude>.5f) continue;
                    int j=8+3*side;
                    int a=System.Array.IndexOf(joints,bones[j]), m=System.Array.IndexOf(joints,bones[j+1]);
                    int w=System.Array.IndexOf(joints,bones[j+2]);
                    if (a<0 || m<0 || w<0) continue;
                    Vector3 across=bind[w].inverse.MultiplyPoint3x4(Vector3.zero)-bind[a].inverse.MultiplyPoint3x4(Vector3.zero);
                    Vector3 back=Vector3.Cross(up,across).normalized*(side==0?-1:1);
                    if (bind[hips].determinant<0) back=-back;
                    upperBack[side]=bind[a].MultiplyVector(back).normalized;
                    lowerBack[side]=bind[m].MultiplyVector(back).normalized;
                    handBack[side]=bind[w].MultiplyVector(back).normalized;
                    handAxis[side]=bind[w].MultiplyVector(across).normalized;
                }
                if (lowerBack[0].sqrMagnitude>.5f && lowerBack[1].sqrMagnitude>.5f &&
                    calfRight[0].sqrMagnitude>.5f && calfRight[1].sqrMagnitude>.5f) return;
            }
        }

        public void Restore()
        {
            if (!changed) return;
            for (int i=0;i<bones.Length;i++)
                if (bones[i])
                {
                    bones[i].localPosition=saved[i].position;
                    bones[i].localRotation=saved[i].rotation;
                }
            changed=false;
        }

        public void Snapshot()
        {
            shoulderCenter=(b.leftUpperArm.position+b.rightUpperArm.position)*.5f;
            for (int i=0;i<bones.Length;i++)
                if (bones[i]) saved[i]=new Pose(bones[i].localPosition,bones[i].localRotation);
            changed=true;
        }

        // Keep the solver's spine and head stationary while giving the hip
        // joint the calibrated sensor rotation in the avatar's own axes.
        public void AlignPelvis(Quaternion rotation)
        {
            if (!b.pelvis || !b.spine) return;
            var spine=new Pose(b.spine.position,b.spine.rotation);
            b.pelvis.rotation=rotation;
            b.spine.SetPositionAndRotation(spine.position,spine.rotation);
        }

        // In a recline, use the chest's lateral axis to correct belt tilt.
        // Never derive the target or the blend weight from the thighs. Lifting
        // one knee must leave a stationary pelvis alone. A minimal swing
        // preserves the belt's flexion around the lateral axis.
        public static Quaternion Reclined(Quaternion hip,Quaternion chest)
        {
            float weight=Mathf.Clamp01((Vector3.Dot(chest*Vector3.forward,Vector3.up)-.4f)*3);
            if(weight<=0) return hip;
            var axis=hip*Vector3.right;
            var target=chest*Vector3.right;
            float angle=Mathf.Abs(Vector3.SignedAngle(axis,target,Vector3.Cross(axis,target)));
            // Leave small natural twists alone and reject opposite-facing
            // sensor frames without choosing an arbitrary half-turn.
            weight*=Mathf.Clamp01((angle-5)/10)*Mathf.Clamp01((80-angle)/25);
            if(weight<=0) return hip;
            return Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(axis,target),
                System.Math.Min(40,angle)*weight)*hip;
        }

        // World-space solver output can fold the spine abruptly when the
        // stock feet start stepping. Build the untracked trunk from authored
        // local landmarks, keeping the actual head target as the anchor.
        readonly Pose[] restBack=new Pose[6];
        internal bool BackReady { get; private set; }
        public void ReadStandingPose(Transform root,Transform pelvis,Transform spine,Transform chest,
            Transform high,Transform neck,Transform head)
        {
            ReadStandingPose(CaptureStandingPose(root,pelvis,spine,chest,high,neck,head));
        }

        internal static Pose?[] CaptureStandingPose(Transform root,params Transform[] joints)
        {
            var pose=new Pose?[joints.Length];
            var inverse=Quaternion.Inverse(root.rotation);
            for(int i=0;i<joints.Length;i++)
                if(joints[i]) pose[i]=new Pose(root.InverseTransformPoint(joints[i].position),inverse*joints[i].rotation);
            return pose;
        }

        internal void ReadStandingPose(Pose?[] pose)
        {
            BackReady=false;
            if(pose==null) return;
            for(int i=0;i<restBack.Length;i++)
            {
                if(!bones[i]) continue;
                if(!pose[i].HasValue) return;
                restBack[i]=pose[i].Value;
            }
            BackReady=restBack[5].position.y>restBack[0].position.y;
        }

        void PlaceBack(Quaternion torso,Vector3 head,float scale,float balance,Quaternion heading,float legAdjustment)
        {
            var up=torso*Vector3.up;
            var offset=head-b.pelvis.position;
            var back=(restBack[5].position-restBack[0].position)*scale-Vector3.up*legAdjustment;
            var rest=torso*back;
            // Crouch depth is already handled by the legs. A low head
            // should not flip the back direction or force a forward fold.
            var axis=Vector3.ProjectOnPlane(offset,up)+up*Mathf.Max(rest.magnitude*.5f,Vector3.Dot(offset,up));
            var lean=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(rest,axis),32);
            var frame=Quaternion.AngleAxis(balance,torso*Vector3.forward)*lean*torso;
            // Build down from the head. The predicted hip point guides the
            // lean, but any remaining reach error moves the pelvis as a unit
            // instead of lengthening the lumbar joints. Only the player's
            // explicit leg/torso trim changes the authored proportions.
            b.pelvis.position=head-frame*back;
            int anchor=b.chest ? 2 : b.neck ? 4 : 1;
            float span=Mathf.Max(.001f,restBack[anchor].position.y-restBack[0].position.y);
            for(int i=1;i<=4;i++)
            {
                if(!bones[i]) continue;
                var p=restBack[i];
                float share=Mathf.Clamp01((p.position.y-restBack[0].position.y)/span);
                var local=(p.position-restBack[5].position)*scale+Vector3.up*(legAdjustment*(1-share));
                var point=head+frame*local;
                // Share axial twist between the lower spine and the chest.
                var rotation=i==1 && b.chest ? frame*Quaternion.Inverse(torso)*
                    Quaternion.Slerp(heading,torso,Mathf.Clamp(share,.25f,.65f)) : frame;
                bones[i].SetPositionAndRotation(point,rotation*p.rotation);
            }
        }

        // Move the thigh sockets as a pair. Swing the back toward the solved
        // head. Keep the chest-to-head chain rigid so discrepancies between
        // predicted and solved hip height cannot shorten the neck.
        public void Stand(Vector3 sockets,Quaternion pelvis,bool torsoTracked,
            Quaternion? torso=null,float counterRoll=0,float scale=0,Vector3? headTarget=null,Quaternion? heading=null,float legAdjustment=0)
        {
            var head=new Pose(b.head.position,b.head.rotation);
            var spine=new Pose(b.spine.position,b.spine.rotation);
            // Discard any residual tracked knee swivel on handover.
            kneeAngle[0]=kneeAngle[1]=kneeRadius[0]=kneeRadius[1]=0;
            var pivot=b.pelvis.position;
            b.pelvis.rotation=pelvis;
            b.pelvis.position+=sockets-(b.leftThigh.position+b.rightThigh.position)*.5f;
            if(!torsoTracked && BackReady && torso.HasValue && scale>0)
            {
                var target=headTarget ?? head.position;
                PlaceBack(torso.Value,target,scale,counterRoll,heading ?? torso.Value,legAdjustment);
                b.head.SetPositionAndRotation(target,head.rotation);
                shoulderCenter=(b.leftUpperArm.position+b.rightUpperArm.position)*.5f;
                return;
            }
            var swing=torsoTracked ? Quaternion.identity : Quaternion.RotateTowards(Quaternion.identity,
                Quaternion.FromToRotation(head.position-pivot,head.position-b.pelvis.position),32);
            b.spine.SetPositionAndRotation(b.pelvis.position+swing*(spine.position-pivot),swing*spine.rotation);
            var residual=head.position-b.head.position;
            var anchor=b.chest ? b.chest : b.neck ? b.neck : b.spine;
            float length=Mathf.Max(.01f,Vector3.Distance(b.pelvis.position,anchor.position));
            float share=Mathf.Clamp01(Vector3.Distance(pivot,spine.position)/length);
            b.spine.position+=residual*share;
            anchor.position+=head.position-b.head.position;
            b.head.SetPositionAndRotation(head.position,head.rotation);
            shoulderCenter=(b.leftUpperArm.position+b.rightUpperArm.position)*.5f;
        }

        public void Proportions(float metres,Quaternion? pelvis=null)
        {
            if (!b.pelvis || !b.spine || metres==0) return;
            Vector3 spine=b.spine.position;
            b.pelvis.position+=(pelvis ?? Quaternion.identity)*Vector3.up*metres;
            b.spine.position=spine;
        }

        public void Spine(Quaternion hip, Quaternion chest, Quaternion? middle, Quaternion? high, float weight)
        {
            if (!b.spine || !b.chest || !b.head || weight<=0) return;
            var head = new Pose(b.head.position,b.head.rotation);
            var anchor = b.neck ? b.neck : b.head;
            var neck = new Pose(anchor.position,anchor.rotation);
            var thorax=b.chest.rotation;
            // Distribute hip/chest twist without counting the chest sensor twice.
            var twist = Quaternion.RotateTowards(Quaternion.identity,chest*Quaternion.Inverse(hip),75);
            var mid = middle.HasValue ? middle.Value*Quaternion.Inverse(hip) : Quaternion.Slerp(Quaternion.identity,twist,.38f);
            b.spine.rotation=Quaternion.Slerp(Quaternion.identity,Quaternion.RotateTowards(Quaternion.identity,mid,35),weight*.55f)*b.spine.rotation;
            b.chest.rotation=thorax;
            if (upper)
            {
                var target=high.HasValue ? high.Value*Quaternion.Inverse(chest) : Quaternion.Slerp(Quaternion.identity,twist,.14f);
                upper.rotation=Quaternion.Slerp(Quaternion.identity,Quaternion.RotateTowards(Quaternion.identity,target,24),weight)*upper.rotation;
            }
            anchor.SetPositionAndRotation(neck.position,neck.rotation);
            b.head.SetPositionAndRotation(head.position,head.rotation);
        }

        // Analytic two-link solution with fixed endpoint orientation. Extend both
        // segments in the same proportion, never just the wrist.
        static void Solve(Transform a,Transform m,Transform e,Vector3 end,Quaternion rot,
            float l,float r,Vector3 pole,float maxStretch)
        {
            Vector3 start=a.position, axis=end-start;
            float d=axis.magnitude;
            if (d<.0001f || l<.001f || r<.001f) return;
            axis/=d;
            float extension=Mathf.Clamp(d/(l+r),1,maxStretch);
            l*=extension; r*=extension;
            d=Mathf.Clamp(d,Mathf.Abs(l-r)+.00001f,l+r);
            float along=(l*l-r*r+d*d)/(2*d);
            Vector3 bend=Vector3.ProjectOnPlane(pole,axis);
            if (bend.sqrMagnitude<1e-7f) bend=Vector3.Cross(axis,Mathf.Abs(axis.y)<.9f?Vector3.up:Vector3.right);
            Vector3 elbow=start+axis*along+bend.normalized*Mathf.Sqrt(Mathf.Max(0,l*l-along*along));
            end=start+axis*d;
            a.rotation=Quaternion.FromToRotation(m.position-start,elbow-start)*a.rotation;
            m.position=elbow;
            m.rotation=Quaternion.FromToRotation(e.position-elbow,end-elbow)*m.rotation;
            e.SetPositionAndRotation(end,rot);
        }

        public void Leg(int side,Vector3 foot,Quaternion rot,Quaternion basis,Vector3? sensor,
            Quaternion? orientation,float influence,float adjustment,float dt,Quaternion? shinFacing=null,bool planted=false)
        {
            int j=14+side*3, k=4+side*2;
            var thigh=bones[j]; var knee=bones[j+1]; var ankle=bones[j+2];
            if (!thigh || !knee || !ankle) return;
            var axis=(foot-thigh.position).normalized;
            if (axis.sqrMagnitude<.5f) return;
            // Transport the forward bend plane with the raised leg. A raw knee
            // point near the hip/ankle axis has almost no directional confidence.
            // Do the swing in pelvis space. Flattening the pelvis to yaw
            // reverses forward as a supine player rolls through 90 degrees.
            var localAxis=Quaternion.Inverse(basis)*axis;
            var forward=basis*(Quaternion.FromToRotation(Vector3.down,localAxis)*Vector3.forward);
            var right=Vector3.Cross(forward,axis).normalized;
            float desired=0;
            if (orientation.HasValue)
            {
                var lateral=Vector3.ProjectOnPlane(orientation.Value*Vector3.right,axis);
                // A tracker aligned with the limb or turned backwards has
                // no reliable signed side. Fade it out before +/-180 degrees.
                float turn=Vector3.SignedAngle(right,lateral,axis);
                desired=Mathf.Clamp(turn,-60,60)*Mathf.Clamp01((180-Mathf.Abs(turn))/70)*
                    Mathf.Clamp01(lateral.sqrMagnitude*4);
            }
            if(shinFacing.HasValue)
            {
                // A calibrated shin points from the ankle back to the knee.
                // Keep a reliable knee point authoritative when both are present.
                var up=shinFacing.Value*Vector3.up;
                if(!sensor.HasValue) sensor=foot+up*Length(k+1);
                var lateral=Vector3.ProjectOnPlane(shinFacing.Value*Vector3.right,axis);
                float turn=Vector3.SignedAngle(right,lateral,axis);
                float confidence=Mathf.Clamp01((120-Mathf.Abs(turn))/50)*Mathf.Clamp01(lateral.sqrMagnitude*4);
                desired=Mathf.Lerp(desired,Mathf.Clamp(turn,-60,60),confidence*(orientation.HasValue?.35f:1));
            }
            float radius=0, responsiveness=35;
            if (sensor.HasValue)
            {
                var v=sensor.Value-thigh.position;
                float front=Vector3.Dot(v,forward), lateral=Vector3.Dot(v,right);
                desired=LimbMath.Knee(front,-lateral,desired,orientation.HasValue || shinFacing.HasValue,influence);
                float distance=Mathf.Sqrt(lateral*lateral+Mathf.Max(0,front)*Mathf.Max(0,front));
                radius=Mathf.Clamp(distance-.02f,0,.095f)*influence;
                responsiveness+=55*Mathf.Clamp01((distance-.105f)/.085f);
            }
            else desired*=influence;
            kneeRadius[side]=Mathf.Lerp(kneeRadius[side],radius,1-Mathf.Exp(-25*dt));
            kneeAngle[side]=Mathf.MoveTowards(kneeAngle[side],
                Mathf.Lerp(kneeAngle[side],desired,1-Mathf.Exp(-responsiveness*dt)),360*dt);
            float factor=1+adjustment/Mathf.Max(.01f,Length(k)+Length(k+1));
            float endpointDistance=Vector3.Distance(thigh.position,foot);
            if(planted)
            {
                // The pelvis follows the rigid back. Keep the resting knee
                // bend through small weight shifts, with the same 3.5% cap
                // used for tracked knee clearance. Release unreachable plants.
                float relaxed=(Length(k)+Length(k+1))*factor*.997f;
                factor*=Mathf.Clamp(endpointDistance/Mathf.Max(.01f,relaxed),1,1.035f);
            }
            else factor*=LimbMath.BendScale(endpointDistance,Length(k)*factor,Length(k+1)*factor,kneeRadius[side]);
            var pole=Quaternion.AngleAxis(kneeAngle[side],axis)*forward;
            Solve(thigh,knee,ankle,foot,rot,Length(k)*factor,Length(k+1)*factor,pole,1);
            if (calfRight[side].sqrMagnitude<.5f) return;

            // The incoming solver can roll a segment by 180 degrees without
            // changing either endpoint. Rebuild both hinge axes from the
            // actual bend plane, even at full extension or across the midline.
            var hinge=Vector3.Cross(pole,axis).normalized;
            var mid=knee.position;
            var tip=ankle.position;
            var shin=(tip-mid).normalized;
            var calfRotation=knee.rotation;
            AlignRoll(thigh,(mid-thigh.position).normalized,thighRight[side],hinge);
            knee.SetPositionAndRotation(mid,calfRotation);
            AlignRoll(knee,shin,calfRight[side],hinge);
            var neutral=Quaternion.LookRotation(hinge,shin)*footBind[side];
            // Fade impossible rotations toward neutral near the half-turn
            // so noise on opposite sides of 180 cannot flip the foot.
            float angle=Quaternion.Angle(neutral,rot);
            float limit=80*Mathf.Clamp01((180-angle)/55);
            ankle.SetPositionAndRotation(tip,Quaternion.RotateTowards(neutral,rot,limit));
        }

        // VRIK solves a second triangle through the toes and writes their
        // world rotation separately. Replacing just the parent foot then
        // carries that residual toe bend into the tracked pose. Keep the
        // prefab's local toe angle, including digitigrade rigs. Snapshot
        // restores the incoming local transform before the next solve.
        public void TrackedFoot(int side,Quaternion rotation,Quaternion? toeLocal)
        {
            var foot=bones[16+3*side];
            if(!foot) return;
            foot.rotation=rotation;
            var toes=bones[20+side];
            if(toeLocal.HasValue && toes && toes.parent==foot)
                toes.localRotation=toeLocal.Value;
        }

        public void Arm(int side,Vector3 grip,Quaternion rotation,Quaternion facing,float factor,bool emulate,
            float dt,bool centerPalm=true,Vector3? shoulderMotion=null,Vector3? tracker=null,
            float influence=1,float strength=.25f,Vector3? authoredGrip=null,Quaternion? elbowFacing=null,bool estimateElbows=true)
        {
            int j=8+side*3;
            Transform shoulder=bones[6+side], arm=bones[j], elbow=bones[j+1], hand=bones[j+2];
            if (!arm || !elbow || !hand) return;
            float sign=side==0?-1:1;
            // The wrist-to-grip offset includes palm thickness. Keep it in hand
            // space so the hand stays on the grip throughout a controller turn.
            var fingerOffset=centerPalm ? Vector3.ClampMagnitude(Vector3.Scale(palm[side],hand.lossyScale),.115f) : Vector3.zero;
            var palmOffset=authoredGrip ?? fingerOffset;
            var wrist=grip-rotation*palmOffset;
            var delta=wrist-arm.position;
            strength=Mathf.Clamp01(strength);
            if (shoulder && strength>0 && (emulate || shoulderMotion.HasValue))
            {
                var local=Quaternion.Inverse(facing)*delta.normalized;
                float gain=1-Mathf.Exp(-18*dt);
                float lift=Mathf.Clamp((local.y+.22f)*11,-2,13);
                float reach=Mathf.Clamp(local.z*10,-7,10);
                if (estimateElbows && !tracker.HasValue && !shoulderMotion.HasValue)
                {
                    // Add protraction on a cross-body reach, easing into the
                    // existing shoulder limits as the arm extends.
                    float demand=Mathf.Clamp01(delta.magnitude/Mathf.Max(.01f,ArmLength(side)*factor));
                    reach=Mathf.Clamp(reach+7*Mathf.Max(0,-sign*local.x)*demand,-7,12);
                    lift=Mathf.Clamp(lift+4*Mathf.Max(0,local.y)*demand,-2,15);
                }
                if (shoulderMotion.HasValue)
                {
                    var movement=Quaternion.Inverse(facing)*shoulderMotion.Value;
                    lift=Mathf.Clamp(movement.y*150,-7,15);
                    reach=Mathf.Clamp(movement.z*150,-10,12);
                }
                shoulderLift[side]=Mathf.Lerp(shoulderLift[side],lift,gain);
                shoulderReach[side]=Mathf.Lerp(shoulderReach[side],reach,gain);
                shoulder.rotation=facing*Quaternion.Euler(0,-sign*strength*shoulderReach[side],sign*strength*shoulderLift[side])
                    *Quaternion.Inverse(facing)*shoulder.rotation;
            }
            var axis=(wrist-arm.position).normalized;
            if (axis.sqrMagnitude<.5f)
            {
                hand.rotation=rotation;
                ResetElbow(side);
                return;
            }
            // Carry the T-pose hinge around the shoulder. Projecting one
            // fixed downward vector flips the hinge when reaching along it.
            var localAxis=Quaternion.Inverse(facing)*axis;
            float across=Mathf.Clamp01(-sign*localAxis.x);
            float down=12*Mathf.Max(0,localAxis.z)+65*across+38*Mathf.Max(0,localAxis.y);
            var lateralAxis=Vector3.right*sign;
            var swing=Quaternion.FromToRotation(lateralAxis,localAxis);
            // On the far side of the chest the reach can be opposite to
            // the T-pose. Route the swing through forward before that point.
            if (across>.55f)
            {
                var viaFront=Quaternion.FromToRotation(Vector3.forward,localAxis)*
                    Quaternion.FromToRotation(lateralAxis,Vector3.forward);
                swing=Quaternion.Slerp(swing,viaFront,Mathf.Clamp01((across-.55f)/.35f));
            }
            var reference=facing*swing*Quaternion.AngleAxis(-down,Vector3.right)*(-Vector3.forward);
            float desired=0;
            if (tracker.HasValue)
            {
                var v=tracker.Value-arm.position;
                var tangent=Vector3.Cross(axis,reference);
                float outward=Vector3.Dot(v,reference), lateral=Vector3.Dot(v,tangent);
                desired=LimbMath.Elbow(outward,lateral,influence);
            }
            // An extended arm has no reliable bend plane, even when tracker
            // mounting offsets put the sensor well away from the arm axis.
            float l=Length(2*side)*factor, r=Length(2*side+1)*factor;
            float extension=Mathf.Clamp01(((wrist-arm.position).magnitude/Mathf.Max(.01f,l+r)-.90f)/.08f);
            if (extension>0)
            {
                float neutral=0;
                // On a side reach the elbow points behind the torso. Fade
                // this cue away for forward reaches and across the chest.
                var rear=Vector3.ProjectOnPlane(facing*(-Vector3.forward),axis);
                float sideReach=Mathf.Clamp01((sign*localAxis.x-.35f)/.4f);
                if (sideReach>0)
                    neutral=Vector3.SignedAngle(reference,rear,axis)*sideReach;
                float rollHint=0;
                if (tracker.HasValue && elbowFacing.HasValue)
                {
                    var backHint=Vector3.ProjectOnPlane(elbowFacing.Value*(-Vector3.forward),axis);
                    var rest=Quaternion.AngleAxis(neutral,axis)*reference;
                    if (backHint.sqrMagnitude>.2f)
                    {
                        float tilt=Vector3.SignedAngle(rest,backHint,axis);
                        float trust=Mathf.Clamp01((85-Mathf.Abs(tilt))/45);
                        rollHint=Mathf.Clamp(tilt,-35,35)*influence*trust;
                    }
                }
                // Keep a credible bend measurement on a near-straight
                // cross-body reach. Only reject it when geometrically implausible.
                float weight=sideReach;
                if (tracker.HasValue)
                {
                    float measured=Vector3.ProjectOnPlane(tracker.Value-arm.position,axis).magnitude;
                    float reach=(wrist-arm.position).magnitude;
                    float along=(l*l-r*r+reach*reach)/(2*reach);
                    float possible=Mathf.Sqrt(Mathf.Max(0,l*l-along*along));
                    weight=Mathf.Max(weight,Mathf.Clamp01((measured-possible)/.025f));
                }
                desired=Mathf.Lerp(desired,neutral+rollHint,weight*extension*extension*(3-2*extension));
            }
            elbowAngle[side]=Mathf.MoveTowards(elbowAngle[side],
                Mathf.Lerp(elbowAngle[side],desired,1-Mathf.Exp(-35*dt)),420*dt);
            var pole=Quaternion.AngleAxis(elbowAngle[side],axis)*reference;
            if(estimateElbows)
            {
                var inverse=Quaternion.Inverse(facing);
                // Use the hand's longitudinal axis, never the blade or the
                // grip offset, which includes palm thickness and controller trim.
                var directionHint=palm[side].sqrMagnitude>1e-8f ? palm[side].normalized : handAxis[side];
                var fingers=inverse*(rotation*directionHint);
                var bend=elbows[side].Resolve(sign,localAxis,(wrist-arm.position).magnitude,l,r,
                    inverse*(arm.position-shoulderCenter),Width,fingers,inverse*pole,tracker.HasValue,dt);
                pole=facing*bend;
            }
            else ResetElbow(side);
            Solve(arm,elbow,hand,wrist,rotation,l,r,pole,1.2f);
            if (lowerBack[side].sqrMagnitude<.5f) return;

            var forearm=(hand.position-elbow.position).normalized;
            var normal=Vector3.Cross(axis,pole);
            var back=Vector3.Cross(normal,forearm);
            // Remove wrist flexion before measuring pronation. Only the
            // forearm is limited. The tracked hand keeps its entire rotation.
            var direction=rotation*fingerOffset.normalized;
            var requested=rotation*handBack[side];
            if (direction.sqrMagnitude>.5f && Vector3.Dot(direction,forearm)>-.98f)
                requested=Quaternion.FromToRotation(direction,forearm)*requested;
            requested=Vector3.ProjectOnPlane(requested,forearm);
            float roll=requested.sqrMagnitude>.0025f ? Vector3.SignedAngle(back,requested,forearm) : armRoll[side];
            bool distribute=Twist!=null && Twist.Supports(side);
            float twist=armRoll[side]=distribute ? LimbMath.SkinRoll(roll,armRoll[side],dt,side)
                : LimbMath.Roll(roll,armRoll[side],dt);
            var mid=elbow.position;
            var tip=hand.position;
            var upperAxis=(mid-arm.position).normalized;
            forearm=(tip-mid).normalized;
            var forearmRotation=elbow.rotation;
            AlignRoll(arm,upperAxis,upperBack[side],Vector3.Cross(normal,upperAxis));
            elbow.SetPositionAndRotation(mid,forearmRotation);
            AlignRoll(elbow,forearm,lowerBack[side],Quaternion.AngleAxis(distribute?0:twist,forearm)*Vector3.Cross(normal,forearm));
            hand.SetPositionAndRotation(tip,rotation);
            if (distribute) Twist.Turn(side,twist);
        }

        static void AlignRoll(Transform joint,Vector3 axis,Vector3 localBack,Vector3 desired)
        {
            var actual=Vector3.ProjectOnPlane(joint.rotation*localBack,axis);
            if (actual.sqrMagnitude>.0001f && desired.sqrMagnitude>.0001f)
                joint.rotation=Quaternion.AngleAxis(Vector3.SignedAngle(actual,desired,axis),axis)*joint.rotation;
        }
    }
}
