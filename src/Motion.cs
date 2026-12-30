using UnityEngine;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
        readonly SteamPoses steam=new SteamPoses();
        readonly SlimeFeed slime=new SlimeFeed();
        Body body;
        Quaternion? PhysicalFoot(int side)
        {
            int i=8+side;
            // OpenXR can take over a SteamVR role after the controllers wake.
            // Identify the assigned device independently of the active reader.
            if (!valid[i] || !steam.IsSlimeFoot(side)) return null;
            var mapping=options.mapping[i];
            if(!string.IsNullOrEmpty(mapping) && mapping!=Roles[i] &&
                !string.Equals(mapping,side==0 ? DevicePrefix+"human://LEFT_FOOT" : DevicePrefix+"human://RIGHT_FOOT",
                    System.StringComparison.OrdinalIgnoreCase)) return null;
            return slime.Foot(side);
        }

        Quaternion? FootRotation(int side)
        {
            if(!(Facing(8+side) is Quaternion facing) || !bind.footAxes[side].HasValue) return null;
            var neutral=profile.physicalFoot[side];
            if(Mathf.Abs(Quaternion.Dot(neutral,neutral)-1)<.02f && PhysicalFoot(side) is Quaternion physical)
                facing=origin.rotation*physical*neutral;
            return facing*bind.footAxes[side].Value;
        }

        int lastFootSignals=-1;
        void CheckFootSignals()
        {
            int signals=(PhysicalFoot(0).HasValue?1:0)|(PhysicalFoot(1).HasValue?2:0);
            if(signals==lastFootSignals) return;
            lastFootSignals=signals;
            Debug.Log(Tag+$"Physical SlimeVR foot rotations L={(signals&1)!=0} R={(signals&2)!=0}, OpenXR L={deviceId[8]>0} R={deviceId[9]>0}");
        }

        float toePeak,toeAfter;
        int toeChecks;
        int endpointFrames;
        float headBefore,footBefore,endpointAfter;
        void LockRotation(Transform bone,Quaternion target,ref float before,int side=-1)
        {
            if(endpointFrames<1800) before=Mathf.Max(before,Quaternion.Angle(bone.rotation,target));
            if(side<0) bone.rotation=target;
            else
            {
                var toes=side==0 ? avatar.references.leftToes : avatar.references.rightToes;
                bool measure=toeChecks<3600 && toes && toes.parent==bone && bind.toeLocal[side].HasValue;
                if(measure) toePeak=Mathf.Max(toePeak,Quaternion.Angle(toes.localRotation,bind.toeLocal[side].Value));
                body.TrackedFoot(side,target,bind.toeLocal[side]);
                if(measure)
                {
                    toeAfter=Mathf.Max(toeAfter,Quaternion.Angle(toes.localRotation,bind.toeLocal[side].Value));
                    if(++toeChecks==120 || toeChecks==3600)
                        Debug.Log(Tag+$"Toe bend relative to authored foot pose, {toeChecks} samples, peak before {toePeak:F2} after {toeAfter:F2} deg");
                }
            }
            if(endpointFrames<1800) endpointAfter=Mathf.Max(endpointAfter,Quaternion.Angle(bone.rotation,target));
        }

        Profile profile;
        Transform leftGrip,rightGrip;
        static Quaternion Flat(Quaternion orientation) => Quaternion.Euler(0,orientation.eulerAngles.y,0);
        Quaternion? Facing(int role)
        {
            if (!valid[role] || !rotated[role] || profile==null || (profile.mask & 1<<role)==0) return null;
            var q=profile.neutral[role];
            if (!(Mathf.Abs(Quaternion.Dot(q,q)-1)<.02f)) return null;
            return origin.rotation*raw[role].rotation*q;
        }

        readonly StandingLegs stance=new StandingLegs();
        int standingFrames;
        float peakLift;

        bool LowerTracker(int i) => profile!=null && valid[i] && (profile.mask & 1<<i)!=0;

        bool Stand(float leg,float dt,bool torsoTracked)
        {
            var b=avatar.references;
            if(!options.emulatedLegs || capturing || !rig || !avatarRoot || !b.pelvis || !b.spine || !b.head ||
                !b.leftThigh || !b.rightThigh || !b.leftCalf || !b.rightCalf || !b.leftFoot || !b.rightFoot ||
                !bind.pelvisBind.HasValue || !bind.footAxes[0].HasValue || !bind.footAxes[1].HasValue ||
                !bind.landmarks[8].HasValue || !bind.landmarks[9].HasValue || bind.authoredHeight<=0 || body.LegLength+leg<.2f ||
                LowerTracker(7) || LowerTracker(8) || LowerTracker(9) || LowerTracker(2) ||
                LowerTracker(3) || LowerTracker(13) || LowerTracker(14))
            {
                stance.Reset();
                return false;
            }

            var space=rig.transform.rotation;
            var inverse=Quaternion.Inverse(space);
            var up=space*Vector3.up;
            var floor=rig.transform.position;
            floor+=up*Vector3.Dot(avatarRoot.position-floor,up);
            var eyes=inverse*(head.transform.position-floor);
            var rest=(bind.landmarks[8].Value+bind.landmarks[9].Value)*(.5f*AvatarScale);
            float ankle=Mathf.Clamp(ReferenceHeight+rest.y,.025f,.24f);
            float lead=Mathf.Clamp(-rest.z,0,.18f);
            if(originChanged)
            {
                stance.Reset();
                originChanged=false;
                Debug.Log(Tag+"Recentered emulated stance after tracking origin change");
            }
            if(!stance.Active) { standingFrames=0; peakLift=0; }
            bool hands=leftGrip && rightGrip && solver.leftArm.target && solver.rightArm.target;
            float toe=bind.toeReach>0 ? Mathf.Clamp(bind.toeReach*AvatarScale,.12f*body.LegLength,.28f*body.LegLength) : 0;
            stance.Update(eyes,inverse*head.transform.rotation,ReferenceHeight,body.LegLength+leg,body.HipWidth,ankle,lead,dt,
                hands ? inverse*(GripPoint(0)-floor) : (Vector3?)null,
                hands ? inverse*(GripPoint(1)-floor) : (Vector3?)null,toe,options.hipShift);
            var frame=space*stance.Hips.rotation;
            body.Stand(floor+space*stance.Hips.position,frame*bind.pelvisBind.Value,torsoTracked,
                space*stance.Torso,stance.CounterRoll,AvatarScale,
                solver.spine.headTarget ? solver.spine.headTarget.position : (Vector3?)null,space*stance.Heading,leg);
            for(int side=0;side<2;side++)
            {
                var step=stance.Foot(side);
                var target=floor+space*step.position+up*ankle;
                var rotation=space*step.rotation*bind.footAxes[side].Value;
                body.Leg(side,target,rotation,space*stance.Heading,null,null,0,leg,dt,planted:!torsoTracked && body.BackReady);
                // With a rigid back, an extreme full-height lean can exceed
                // leg reach. Let only that heel rise, leaving the ball on
                // the floor. Never apply this to a tracked foot or a swing.
                if(!torsoTracked && body.BackReady && stance.Lift==0 && step.position.y==0)
                {
                    var foot=side==0 ? b.leftFoot : b.rightFoot;
                    float gap=Vector3.Dot(foot.position-target,up);
                    if(gap>.0001f)
                        rotation=space*step.rotation*StandingLegs.ToePitch(gap,ankle,
                            toe>0 ? toe : .19f*(body.LegLength+leg),out _)*bind.footAxes[side].Value;
                }
                body.TrackedFoot(side,rotation,bind.toeLocal[side]);
            }
            peakLift=Mathf.Max(peakLift,stance.Lift);
            if(standingFrames<1800 && (++standingFrames==60 || standingFrames==1800))
            {
                var lateral=frame*Vector3.right;
                float knees=Vector3.Dot(b.rightCalf.position-b.leftCalf.position,lateral);
                float feet=Vector3.Dot(b.rightFoot.position-b.leftFoot.position,lateral);
                Debug.Log(Tag+$"Emulated legs {standingFrames} frames, eyes {eyes.y:F3}/{ReferenceHeight:F3}, drop {stance.Drop:F3}, peak lift {peakLift:F3}, hip shift {options.hipShift:F0}%, authored back {body.BackReady}, ankle {ankle:F3}, knee spacing {knees:F3}, foot spacing {feet:F3} m");
            }
            return true;
        }

        void Finish()
        {
            if (!avatar || !bodyReady || !origin || !head) return;
            try
            {
                float dt=Mathf.Min(.05f,Time.unscaledDeltaTime);
                var b=avatar.references;
                body.Snapshot();
                var waist=driver.PelvisFrame;
                var hip=waist ?? Flat(b.root.rotation);
                var upper=Facing(12);
                var chest=Facing(4) ?? upper;
                if (chest.HasValue || Facing(11).HasValue)
                    body.Spine(hip,chest ?? Flat(head.transform.rotation),Facing(11),upper,driver.Chest);
                Vector3 left=b.leftFoot ? b.leftFoot.position : Vector3.zero;
                Vector3 right=b.rightFoot ? b.rightFoot.position : Vector3.zero;
                Quaternion leftRot=b.leftFoot ? b.leftFoot.rotation : Quaternion.identity;
                Quaternion rightRot=b.rightFoot ? b.rightFoot.rotation : Quaternion.identity;
                if (waist.HasValue) AlignPelvis(hip);
                float leg=Mathf.Clamp(options.legCm,-15,15)*.01f;
                bool standing=Stand(leg,dt,chest.HasValue || Facing(11).HasValue);
                if(!standing) body.Proportions(leg,hip);
                for (int side=0;side<2;side++)
                {
                    int i=side+2;
                    var foot=side==0?b.leftFoot:b.rightFoot;
                    var shin=Facing(13+side);
                    if (!standing && foot && (shin.HasValue || leg!=0 || (options.fbt && profile!=null && (valid[i] || solver.spine.pelvisTarget ||
                        (side==0?solver.leftLeg.target:solver.rightLeg.target)))))
                    {
                        Vector3? hint=null;
                        if (valid[i] && profile!=null && (profile.mask & 1<<i)!=0)
                            hint=origin.TransformPoint(raw[i].position)+(rotated[i]
                                ? origin.rotation*raw[i].rotation*profile.mount[i] : Vector3.zero);
                        var ankle=side==0?left:right;
                        if(shin.HasValue && positioned[13+side])
                            ankle=origin.TransformPoint(raw[13+side].position)+
                                (deviceId[13+side]<=-100 ? Vector3.zero : origin.rotation*raw[13+side].rotation*profile.ankleMount[side]);
                        body.Leg(side,ankle,side==0?leftRot:rightRot,hip,hint,Facing(i),driver.Legs,leg,dt,shin);
                    }
                    if(foot && FootRotation(side) is Quaternion tracked) LockRotation(foot,tracked,ref footBefore,side);
                    var target=side==0?solver.leftArm.target:solver.rightArm.target;
                    var grip=side==0?leftGrip:rightGrip;
                    if (!grip || !target) { body.ResetElbow(side); continue; }
                    Vector3? shoulder=null;
                    int s=5+side;
                    if (valid[s] && positioned[s] && profile!=null && (profile.mask & 1<<s)!=0)
                        shoulder=origin.TransformPoint(raw[s].position)-head.transform.position-
                            (chest ?? hip)*profile.shoulder[side];
                    float factor=body.ArmScale(side,profile?.armFactor ?? 1,options.armCm);
                    Vector3? elbow = null;
                    if (!capturing && valid[side] && profile!=null && (profile.mask & 1<<side)!=0)
                        elbow = origin.TransformPoint(raw[side].position) + origin.rotation * raw[side].rotation *
                            Vector3.ClampMagnitude(profile.mount[side],.055f);
                    var center=GripPoint(side);
                    var offset=AuthoredGrip(grip,target);
                    var armFrame=chest ?? hip;
                    if(options.emulatedElbows && !elbow.HasValue && !chest.HasValue && !waist.HasValue &&
                        b.chest && bind.chestBind.HasValue)
                        armFrame=b.chest.rotation*Quaternion.Inverse(bind.chestBind.Value);
                    body.Arm(side,center,target.rotation,armFrame,factor,options.shoulders,
                        dt,true,shoulder,elbow,driver.Arms,options.shoulders ? LimbMath.Shoulder(options.shoulderStrength) : 0,offset,Facing(side),options.emulatedElbows);
                    CheckGrip(side,grip,target,side==0?b.leftHand:b.rightHand,center,offset);
                }
                // The headset supplies absolute orientation, including pitch
                // past the neck solver limit. Keep the solved eye position.
                if(b.head && solver.spine.headTarget)
                    LockRotation(b.head,head.transform.rotation*bind.headBind,ref headBefore);
                if(endpointFrames<1800 && (++endpointFrames==60 || endpointFrames==1800))
                    Debug.Log(Tag+$"Rotation over {endpointFrames} frames, peak before head {headBefore:F2} foot {footBefore:F2}, after {endpointAfter:F2} deg. Physical feet {PhysicalFoot(0).HasValue}/{PhysicalFoot(1).HasValue}");
                // Sample the final pose, independent of Unity LateUpdate ordering.
                if (visible && options.markers && !capturing) DrawPoints();
            }
            catch (System.Exception e) { Failed(e); }
        }
        bool bodyReady => body!=null && solver!=null && solver.initiated;

        internal void ApplyHeight()
        {
            if (!rig || profile==null) return;
            try { CommitBase(profile); }
            catch (System.Exception e) { Failed(e); }
        }

        // Anatomical T-pose points in the current head-yaw frame. Neither room
        // origin nor the already bent, tracked limbs define this reference.
        Vector3 Reference(int i,Profile calibration=null)
        {
            if (i==13 || i==14) return Reference(i-5,calibration);
            float height=Mathf.Max(.5f,ReferenceHeight);
            float extra=options.legCm*.01f;
            float sign=(i==0 || i==2 || i==5 || i==8 || i==15)?-1:1;
            float shoulder=body.Width;
            float hip=body.HipWidth;
            int side=sign<0?0:1;
            Vector3 p;
            if (i<bind.landmarks.Length && bind.landmarks[i].HasValue)
            {
                p=bind.landmarks[i].Value*AvatarScale;
                if (i==7) p.y+=extra;
                if (i==2 || i==3)
                {
                    var foot=bind.landmarks[i+6];
                    float lower=foot.HasValue ? Vector3.Distance(p,foot.Value*AvatarScale) : body.LegLength*.5f;
                    p.y+=extra*Mathf.Clamp01(lower/Mathf.Max(.01f,body.LegLength));
                }
            }
            else if (i==10) p=Vector3.zero;
            else if (i==4 || i>=11 && i<=12) p=Vector3.down*height*(i==11?.31f:i==12?.14f:.19f);
            else if (i==7) p=Vector3.down*(height-body.LegLength-body.FootHeight-extra);
            else if (i==8 || i==9) p=new Vector3(sign*hip,-height+body.FootHeight,0);
            else if (i==2 || i==3) p=new Vector3(sign*hip,-height+body.FootHeight+(body.LegLength+extra)*.5f,.025f);
            else
            {
                float factor=body.ArmScale(side,(calibration ?? profile)?.armFactor ?? 1,options.armCm);
                float length=i<2 ? body.UpperArmLength(side) : i>=15 ? body.ArmLength(side) : 0;
                var pivot=bind.landmarks[side+5]*AvatarScale ?? new Vector3(sign*shoulder,-ArmDrop(side),0);
                p=pivot+Vector3.right*(sign*length*factor);
            }
            return head.transform.position+Flat(head.transform.rotation)*p;
        }
    }
}
