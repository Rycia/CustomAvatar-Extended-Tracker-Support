using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.XR;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
        readonly List<XRInputSubsystem> inputs=new List<XRInputSubsystem>();
        object room;
        EventInfo roomEvent;
        bool originChanged;

        // Sample the new origin with the next solved headset pose. Do not
        // recalibrate or move anything in the XR runtime itself.
        void OriginChanged(XRInputSubsystem input) => originChanged=true;
        void RoomChanged(Vector3 position,Quaternion rotation) => originChanged=true;

        void WatchOrigin()
        {
            SubsystemManager.GetSubsystems(inputs);
            foreach(var input in inputs) input.trackingOriginUpdated+=OriginChanged;
            // Beat Saber room adjustments can move the rig without an XR event.
            // This event belongs to an internal Custom Avatars service.
            room=rig.GetType().GetField("_beatSaberUtilities",Flags)?.GetValue(rig);
            roomEvent=room?.GetType().GetEvent("roomAdjustChanged",Flags);
            if(roomEvent?.EventHandlerType==typeof(Action<Vector3,Quaternion>))
                roomEvent.AddEventHandler(room,(Action<Vector3,Quaternion>)RoomChanged);
            else roomEvent=null;
            Debug.Log(Tag+$"Stance origin listeners: XR {inputs.Count}, room {roomEvent!=null}");
        }

        void UnwatchOrigin()
        {
            foreach(var input in inputs) input.trackingOriginUpdated-=OriginChanged;
            inputs.Clear();
            roomEvent?.RemoveEventHandler(room,(Action<Vector3,Quaternion>)RoomChanged);
            roomEvent=null;
            room=null;
            originChanged=false;
            stance.Reset();
        }
    }
}
