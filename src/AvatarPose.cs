using UnityEngine;
using CustomAvatar;
using CustomAvatar.Avatar;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
        Transform avatarRoot;
        // In 5.4.1 the source prefab can disappear between spawning and
        // solver initialization. Retain only local values for that instance.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SpawnedAvatar,BindPose> poses=new();
        sealed class BindPose
        {
            internal Quaternion? pelvisBind,chestBind;
            internal Quaternion headBind=Quaternion.identity;
            internal readonly Quaternion?[] footAxes=new Quaternion?[2], toeLocal=new Quaternion?[2];
            internal readonly Vector3?[] landmarks=new Vector3?[13];
            internal float authoredHeight,toeReach;
            internal Pose?[] back;

            // An inactive prefab may lack a humanoid mapping. Use the live
            // mapping to locate its counterpart without sampling live motion.
            static Transform SourceBone(Transform source,Transform clone,Transform bone)
            {
                if(!bone) return null;
                if(bone==clone) return source;
                var parent=SourceBone(source,clone,bone.parent);
                int index=bone.GetSiblingIndex();
                if(!parent || index>=parent.childCount) return null;
                var child=parent.GetChild(index);
                return child.name==bone.name ? child : null;
            }

            internal BindPose(SpawnedAvatar player)
            {
                var prefab=player.prefab;
                if (!prefab) { Debug.LogWarning(Tag+"Avatar prefab unavailable for T-pose"); return; }
                var rig=prefab.GetComponentInChildren<VRIKManager>(true);
                if (!rig) { Debug.LogWarning(Tag+"Avatar prefab has no VRIKManager"); return; }
                var root=prefab.transform;
                if (rig.references_pelvis)
                    pelvisBind=Quaternion.Inverse(root.rotation)*rig.references_pelvis.rotation;
                var inverse=Quaternion.Inverse(root.rotation);
                if(rig.references_chest) chestBind=inverse*rig.references_chest.rotation;
                if(rig.references_head) headBind=inverse*rig.references_head.rotation;
                if(rig.references_leftFoot) footAxes[0]=inverse*rig.references_leftFoot.rotation;
                if(rig.references_rightFoot) footAxes[1]=inverse*rig.references_rightFoot.rotation;
                if(rig.references_leftToes && rig.references_leftToes.parent==rig.references_leftFoot)
                    toeLocal[0]=rig.references_leftToes.localRotation;
                if(rig.references_rightToes && rig.references_rightToes.parent==rig.references_rightFoot)
                    toeLocal[1]=rig.references_rightToes.localRotation;
                if(rig.references_leftToes && rig.references_leftFoot)
                    toeReach=root.InverseTransformPoint(rig.references_leftToes.position).z-
                        root.InverseTransformPoint(rig.references_leftFoot.position).z;
                var eyes=root.Find("Head");
                if (!eyes) { Debug.LogWarning(Tag+"Avatar prefab has no Head marker"); return; }
                // prefab.eyeHeight already includes the prefab root scale.
                // Keep the height in the same local units as the landmarks,
                // then apply the live root scale once in ReferenceHeight.
                var eye=root.InverseTransformPoint(eyes.position);
                authoredHeight=eye.y;
                var animator=prefab.GetComponentInChildren<Animator>(true);
                var upper=animator && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.UpperChest) : null;
                if(!upper)
                {
                    var live=player.GetComponentInChildren<Animator>(true);
                    if(live && live.isHuman)
                        upper=SourceBone(root,player.transform,live.GetBoneTransform(HumanBodyBones.UpperChest));
                }
                back=Body.CaptureStandingPose(root,rig.references_pelvis,rig.references_spine,rig.references_chest,
                    upper,rig.references_neck,rig.references_head);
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
            }
        }

        internal static void RememberPose(SpawnedAvatar __result)
        {
            if(!__result || !__result.prefab) return;
            try { poses.GetValue(__result,player=>new BindPose(player)); }
            catch(System.Exception error) { Debug.LogWarning(Tag+"Could not cache avatar pose. "+error); }
        }

        BindPose bind;
        float AvatarScale => avatarRoot ? Mathf.Abs(avatarRoot.lossyScale.y) : 1;
        float ReferenceHeight => bind.authoredHeight>0 ? bind.authoredHeight*AvatarScale : body.EyeHeight;
        int hipFrames;
        float maxHipBefore,maxHipAfter;

        // Read the original avatar, never the live animated pose at attach.
        void ReadAvatarPose(SpawnedAvatar player)
        {
            stance.Reset();
            avatarRoot=player.transform;
            bind=poses.TryGetValue(player,out var saved) ? saved : new BindPose(player);
            body.ReadStandingPose(bind.back);
            toePeak=toeAfter=0;
            toeChecks=0;
            hipFrames=endpointFrames=0;
            headBefore=footBefore=endpointAfter=0;
            maxHipBefore=maxHipAfter=0;
            if (bind.landmarks[2].HasValue)
                Debug.Log(Tag+$"Knee marker drop from eyes: estimate {(body.EyeHeight-body.FootHeight-body.LegLength*.5f)*1000:F1} mm, authored {-bind.landmarks[2].Value.y*AvatarScale*1000:F1} mm");
            Debug.Log(Tag+$"Arm marker drop from eyes: original estimate {body.EyeHeight*135:F1} mm, T-pose L {ArmDrop(0)*1000:F1} R {ArmDrop(1)*1000:F1} mm. Pelvis bind={bind.pelvisBind.HasValue}");
        }

        float ArmDrop(int side) => bind.landmarks[5+side].HasValue ?
            -bind.landmarks[5+side].Value.y*AvatarScale : ReferenceHeight*.135f;

        void AlignPelvis(Quaternion hip)
        {
            if (!bind.pelvisBind.HasValue || !avatar.references.pelvis) return;
            var pelvis=avatar.references.pelvis;
            var target=hip*bind.pelvisBind.Value;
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
