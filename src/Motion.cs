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
            if(!(Facing(8+side) is Quaternion facing) || !footAxes[side].HasValue) return null;
            var neutral=profile.physicalFoot[side];
            if(Mathf.Abs(Quaternion.Dot(neutral,neutral)-1)<.02f && PhysicalFoot(side) is Quaternion physical)
                facing=origin.rotation*physical*neutral;
            return facing*footAxes[side].Value;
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
                bool measure=toeChecks<3600 && toes && toes.parent==bone && toeLocal[side].HasValue;
                if(measure) toePeak=Mathf.Max(toePeak,Quaternion.Angle(toes.localRotation,toeLocal[side].Value));
                body.TrackedFoot(side,target,toeLocal[side]);
                if(measure)
                {
                    toeAfter=Mathf.Max(toeAfter,Quaternion.Angle(toes.localRotation,toeLocal[side].Value));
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
                body.Proportions(leg,hip);
                for (int side=0;side<2;side++)
                {
                    int i=side+2;
                    var foot=side==0?b.leftFoot:b.rightFoot;
                    var shin=Facing(13+side);
                    if (foot && (shin.HasValue || leg!=0 || (options.fbt && profile!=null && (valid[i] || solver.spine.pelvisTarget ||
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
                    if (!grip || !target) continue;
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
                    body.Arm(side,center,target.rotation,chest ?? hip,factor,options.shoulders,
                        dt,true,shoulder,elbow,driver.Arms,options.shoulders ? LimbMath.Shoulder(options.shoulderStrength) : 0,offset,Facing(side));
                    CheckGrip(side,grip,target,side==0?b.leftHand:b.rightHand,center,offset);
                }
                // The headset supplies absolute orientation, including pitch
                // past the neck solver limit. Keep the solved eye position.
                if(b.head && solver.spine.headTarget)
                    LockRotation(b.head,head.transform.rotation*headBind,ref headBefore);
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
            if (i<landmarks.Length && landmarks[i].HasValue)
            {
                p=landmarks[i].Value*AvatarScale;
                if (i==7) p.y+=extra;
                if (i==2 || i==3)
                {
                    var foot=landmarks[i+6];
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
                var pivot=landmarks[side+5]*AvatarScale ?? new Vector3(sign*shoulder,-ArmDrop(side),0);
                p=pivot+Vector3.right*(sign*length*factor);
            }
            return head.transform.position+Flat(head.transform.rotation)*p;
        }
    }
}
