#if LEGACY_129
using System;
using CustomAvatar.Avatar;
using CustomAvatar.Tracking;
using UnityEngine;
using UnityEngine.XR;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
        // Custom Avatars 5.3 tracks poses relative to the player container.
        // Select only its local player, excluding previews and remote players.
        object legacyInput;
        Component legacyIK;
        SpawnedAvatar legacyPlayer;
        delegate bool RawPose(DeviceUse use,out Pose pose);
        delegate void ScaleFloor(SpawnedAvatar player,ref Vector3 position);
        RawPose readRaw;
        ScaleFloor scaleFloor;
        bool legacyHeadTracked;

        SpawnedAvatar FindLegacyPlayer()
        {
            foreach(var player in FindObjectsOfType<SpawnedAvatar>())
            {
                if(!player || player.input?.GetType().FullName!="CustomAvatar.Player.VRPlayerInputInternal") continue;
                var manager=Get(player.input,"_avatarManager");
                if(ReferenceEquals(Get(manager,"currentlySpawnedAvatar"),player)) return player;
            }
            return null;
        }

        void BindLegacy(SpawnedAvatar player,Component wrapper)
        {
            legacyPlayer=player;
            legacyInput=player.input;
            legacyIK=wrapper;
            rig=origin=player.transform.parent;
            head=player.head;
            leftGrip=player.leftHand;
            rightGrip=player.rightHand;
            baseNodes[0]=player.pelvis;
            baseNodes[1]=player.leftLeg;
            baseNodes[2]=player.rightLeg;
            var helper=Get(legacyInput,"_trackingHelper");
            readRaw=(RawPose)legacyInput.GetType().GetMethod("TryGetRawPose",Flags)
                .CreateDelegate(typeof(RawPose),legacyInput);
            scaleFloor=(ScaleFloor)helper.GetType().GetMethod("ApplyFloorScaling",Flags)
                .CreateDelegate(typeof(ScaleFloor),helper);
        }

        void FindControllers()
        {
            leftController=rightController=null;
            foreach(var controller in FindObjectsOfType<VRController>())
            {
                if(!controller.isActiveAndEnabled) continue;
                if(controller.node==XRNode.LeftHand) leftController=controller;
                if(controller.node==XRNode.RightHand) rightController=controller;
            }
        }

        void ReadLegacyHead()
        {
            legacyHeadTracked=readRaw(DeviceUse.Head,out raw[10]);
            if(!legacyHeadTracked)
                raw[10]=new Pose(origin.InverseTransformPoint(head.position),Quaternion.Inverse(origin.rotation)*head.rotation);
        }

        static int BaseIndex(DeviceUse use) => use==DeviceUse.Waist ? 7 :
            use==DeviceUse.LeftFoot ? 8 : use==DeviceUse.RightFoot ? 9 : -1;

        bool ReadLegacyBase(int source,out Pose pose)
        {
            pose=Pose.identity;
            if(source<7 || source>9) return false;
            return readRaw(source==7 ? DeviceUse.Waist : source==8 ? DeviceUse.LeftFoot : DeviceUse.RightFoot,out pose);
        }

        // Apply the tracker-local offset once, followed by the game's floor
        // adjustment. No dependency on stock calibration or device discovery.
        static Pose ApplyOffset(Pose sensor,Pose offset) =>
            new Pose(sensor.position+sensor.rotation*offset.position,sensor.rotation*offset.rotation);

        Pose LegacyBase(int i,Quaternion rotation)
        {
            var pose=ApplyOffset(new Pose(raw[i].position,rotation),profile.offsets[i-7]);
            scaleFloor(legacyPlayer,ref pose.position);
            return pose;
        }

        internal static bool LegacyPose(object __instance,DeviceUse __0,ref Pose __1,ref bool __result)
        {
            var bridge=Menu.Bridge;
            int i=BaseIndex(__0);
            if(i<0 || !bridge || !bridge.avatar || !bridge.legacyPlayer ||
                !ReferenceEquals(bridge.legacyInput,__instance)) return true;
            __result=bridge.AllowBase(i,false);
            __1=__result ? bridge.LegacyBase(i,bridge.raw[i].rotation) : Pose.identity;
            return false;
        }

        // AvatarTracking reads poses in LateUpdate, sometimes before the
        // current frame's tracker sample. Refresh the transform before VRIK.
        void PlaceLegacyBase(int i,Quaternion rotation)
        {
            if(!baseNodes[i-7]) return;
            var pose=LegacyBase(i,rotation);
            baseNodes[i-7].transform.SetPositionAndRotation(origin.TransformPoint(pose.position),origin.rotation*pose.rotation);
        }

        void ReleaseLegacy()
        {
            legacyInput=null;
            readRaw=null;
            scaleFloor=null;
            legacyHeadTracked=false;
            legacyIK=null;
            legacyPlayer=null;
        }
    }
}
#endif
