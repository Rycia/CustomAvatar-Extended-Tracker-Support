using UnityEngine;
using CustomAvatar;
using CustomAvatar.Avatar;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
        Transform avatarRoot;
        Quaternion? pelvisBind;
        Quaternion headBind;
        readonly Quaternion?[] footAxes=new Quaternion?[2], toeLocal=new Quaternion?[2];
        readonly Vector3?[] landmarks=new Vector3?[13];
        float authoredHeight;
        float AvatarScale => avatarRoot ? Mathf.Abs(avatarRoot.lossyScale.y) : 1;
        float ReferenceHeight => authoredHeight>0 ? authoredHeight*AvatarScale : body.EyeHeight;
        int hipFrames;
        float maxHipBefore,maxHipAfter;

        // Read the original avatar, never the live animated pose at attach.
        void ReadAvatarPose(SpawnedAvatar player)
        {
            avatarRoot=player.transform;
            pelvisBind=null;
            headBind=Quaternion.identity;
            footAxes[0]=footAxes[1]=toeLocal[0]=toeLocal[1]=null;
            toePeak=toeAfter=0;
            toeChecks=0;
            System.Array.Clear(landmarks,0,landmarks.Length);
            authoredHeight=0;
            hipFrames=endpointFrames=0;
            headBefore=footBefore=endpointAfter=0;
            maxHipBefore=maxHipAfter=0;
            var prefab=player.prefab;
            if (!prefab) return;
            var rig=prefab.GetComponentInChildren<VRIKManager>(true);
            if (!rig) return;
            var root=prefab.transform;
            if (rig.references_pelvis)
                pelvisBind=Quaternion.Inverse(root.rotation)*rig.references_pelvis.rotation;
            var inverse=Quaternion.Inverse(root.rotation);
            if(rig.references_head) headBind=inverse*rig.references_head.rotation;
            if(rig.references_leftFoot) footAxes[0]=inverse*rig.references_leftFoot.rotation;
            if(rig.references_rightFoot) footAxes[1]=inverse*rig.references_rightFoot.rotation;
            if(rig.references_leftToes && rig.references_leftToes.parent==rig.references_leftFoot)
                toeLocal[0]=rig.references_leftToes.localRotation;
            if(rig.references_rightToes && rig.references_rightToes.parent==rig.references_rightFoot)
                toeLocal[1]=rig.references_rightToes.localRotation;
            var eyes=root.Find("Head");
            if (!eyes) return;
            authoredHeight=prefab.eyeHeight;
            var eye=root.InverseTransformPoint(eyes.position);
            var animator=prefab.GetComponentInChildren<Animator>(true);
            var upper=animator && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.UpperChest) : null;
            Transform[] points={null,null,rig.references_leftCalf,rig.references_rightCalf,
                rig.references_chest,rig.references_leftUpperArm,rig.references_rightUpperArm,
                rig.references_pelvis,rig.references_leftFoot,rig.references_rightFoot,null,
                rig.references_spine,upper};
            for(int i=2;i<points.Length;i++)
            {
                if (!points[i]) continue;
                var relative=root.InverseTransformPoint(points[i].position)-eye;
                if (i==5 || i==6)
                {
                    if (relative.y>=0 || -relative.y>authoredHeight*.4f) continue;
                }
                landmarks[i]=relative;
            }
            if (landmarks[2].HasValue)
                Debug.Log(Tag+$"Knee marker drop from eyes: estimate {(body.EyeHeight-body.FootHeight-body.LegLength*.5f)*1000:F1} mm, authored {-landmarks[2].Value.y*AvatarScale*1000:F1} mm");
            Debug.Log(Tag+$"Arm marker drop from eyes: original estimate {body.EyeHeight*135:F1} mm, T-pose L {ArmDrop(0)*1000:F1} R {ArmDrop(1)*1000:F1} mm. Pelvis bind={pelvisBind.HasValue}");
        }

        float ArmDrop(int side) => landmarks[5+side].HasValue ?
            -landmarks[5+side].Value.y*AvatarScale : ReferenceHeight*.135f;

        void AlignPelvis(Quaternion hip)
        {
            if (!pelvisBind.HasValue || !avatar.references.pelvis) return;
            var pelvis=avatar.references.pelvis;
            var target=hip*pelvisBind.Value;
            if (hipFrames<1800) maxHipBefore=Mathf.Max(maxHipBefore,Quaternion.Angle(pelvis.rotation,target));
            body.AlignPelvis(target);
            if (hipFrames>=1800) return;
            maxHipAfter=Mathf.Max(maxHipAfter,Quaternion.Angle(pelvis.rotation,target));
            hipFrames++;
            if (hipFrames==60 || hipFrames==1800)
                Debug.Log(Tag+$"Pelvis deviation from calibrated target over {hipFrames} frames: before {maxHipBefore:F2} after {maxHipAfter:F2} deg");
        }
    }
}
