using UnityEngine;
#if !LEGACY_129
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif
using UnityEngine.XR;
using CommonUsages=UnityEngine.XR.CommonUsages;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
#if !LEGACY_129
        readonly InputAction[] switches=new InputAction[4];
#endif
        VRController leftController,rightController;

#if !LEGACY_129
        void BindCalibrationControls()
        {
            for (int i=0;i<4;i++)
            {
                string hand=i<2 ? "LeftHand" : "RightHand";
                string path="<XRController>{"+hand+"}/";
                bool grip=(i&1)!=0;
                var action=switches[i]=map.AddAction(hand+(grip?"Grip":"Trigger"),InputActionType.PassThrough);
                action.AddBinding(path+(grip?"grip":"trigger"));
                action.AddBinding(path+(grip?"gripPressed":"triggerPressed"));
                if (grip) action.AddBinding(path+"squeeze");
            }
        }

        void LogControllerBindings()
        {
            Debug.Log(Tag+$"Calibration inputs L trigger/grip {switches[0].controls.Count}/{switches[1].controls.Count}, R {switches[2].controls.Count}/{switches[3].controls.Count}, game controllers {leftController!=null}/{rightController!=null}");
        }
#else
        void LogControllerBindings() =>
            Debug.Log(Tag+$"Legacy XR calibration, game controllers {leftController!=null}/{rightController!=null}");
#endif
        int ReadButtons()
        {
            int mask=0;
#if !LEGACY_129
            for(int i=0;i<4;i++)
            {
                var controls=switches[i].controls;
                for(int k=0;k<controls.Count;k++)
                {
                    if (controls[k] is AxisControl c && c.device.added && c.ReadValue()>=.65f)
                    {
                        mask|=1<<i;
                        break;
                    }
                }
            }
#endif
            return mask | ReadHand(XRNode.LeftHand,leftController) |
                (ReadHand(XRNode.RightHand,rightController)<<2);
        }

        static int ReadHand(XRNode side,VRController controller)
        {
            var d=InputDevices.GetDeviceAtXRNode(side);
            bool trigger=(controller &&
#if !LEGACY_129
                !controller.mouseMode &&
#endif
                controller.triggerValue>=.65f) ||
                (d.TryGetFeatureValue(CommonUsages.triggerButton,out bool t) && t) ||
                (d.TryGetFeatureValue(CommonUsages.trigger,out float analog) && analog>=.65f);
            bool grip=(d.TryGetFeatureValue(CommonUsages.gripButton,out bool g) && g) ||
                (d.TryGetFeatureValue(CommonUsages.grip,out float squeeze) && squeeze>=.65f);
            return (trigger?1:0)|(grip?2:0);
        }
    }
}
