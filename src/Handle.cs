using System;
using System.Collections;
using UnityEngine;
using UnityEngine.XR;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
        float nextHandleScan;
        readonly Vector3[] handleCenter = new Vector3[2];

        Vector3 GripPoint(int side) =>
            (side==0 ? leftGrip : rightGrip).TransformPoint(handleCenter[side]);

        // Custom Avatars already scaled the wrist target relative to its
        // controller view. Use that delta once, at the visible grip center.
        static Vector3? AuthoredGrip(Transform view,Transform target)
        {
            if (target.parent!=view || target.localPosition.sqrMagnitude<1e-8f) return null;
            return Quaternion.Inverse(target.rotation)*(view.position-target.position);
        }

        readonly int[] gripSamples=new int[2];
        readonly float[] maxTurnError=new float[2];
        void CheckGrip(int side,Transform view,Transform target,Transform hand,Vector3 center,Vector3? offset)
        {
            if (!hand || gripSamples[side]>=1800) return;
            int n=++gripSamples[side];
            float angle=Quaternion.Angle(target.rotation,hand.rotation);
            maxTurnError[side]=n==1?angle:Mathf.Max(maxTurnError[side],angle);
            if (n!=30 && n!=1800) return;
            var wrist=view.InverseTransformPoint(target.position);
            var delta=Quaternion.Inverse(view.rotation)*(hand.position-center);
            float error=offset.HasValue ? (hand.position+hand.rotation*offset.Value-center).magnitude*1000 : -1;
            Debug.Log(Tag+$"Grip {side} frame {n} authored={offset.HasValue} wrist={wrist:F4} solved={delta:F4} error={error:F2}mm peak turn error={maxTurnError[side]:F2}deg");
        }

        // These are the same physical handle meshes that Custom Avatars hides
        // when showing render models. Exclude the pointer, trail and fake bloom.
        void RefreshHandles()
        {
            if (Time.unscaledTime < nextHandleScan) return;
            nextHandleScan=Time.unscaledTime+2;
            try
            {
#if !LEGACY_129
                var manager=Get(rig,"_vrControllerVisualsManager");
                if (manager==null) return;
                foreach (Component visual in (IEnumerable)Get(manager,"_vrControllerVisuals"))
                {
                    if (!visual || !visual.gameObject.activeInHierarchy) continue;
                    var controller=visual.GetComponent<VRController>();
                    if (!controller || !controller.viewAnchorTransform) continue;
                    int side=controller.node==XRNode.LeftHand ? 0 : controller.node==XRNode.RightHand ? 1 : -1;
                    if (side<0) continue;
                    var anchor=controller.viewAnchorTransform;
#else
                FindControllers();
                for(int side=0;side<2;side++)
                {
                    var controller=side==0 ? leftController : rightController;
                    if (!controller) continue;
                    var anchor=controller.transform;
#endif
                    var model=anchor.Find("Normal");
                    if (!model) model=anchor.Find("Glowing");
                    if (!model) continue;
                    var meshes=model.GetComponentsInChildren<MeshFilter>(true);
                    float longest=.045f;
                    Vector3? best=null;
                    foreach (var filter in meshes)
                    {
                        var mesh=filter.sharedMesh;
                        if (!mesh) continue;
                        var bounds=mesh.bounds;
                        var size=Vector3.Scale(bounds.size,filter.transform.lossyScale);
                        float length=Mathf.Max(Mathf.Abs(size.x),Mathf.Max(Mathf.Abs(size.y),Mathf.Abs(size.z)));
                        if (length<longest || length>.32f) continue;
                        var center=anchor.InverseTransformPoint(filter.transform.TransformPoint(bounds.center));
                        if (center.sqrMagnitude>.04f) continue;
                        longest=length;
                        best=center;
                    }
                    if (!best.HasValue) continue;
                    if ((handleCenter[side]-best.Value).sqrMagnitude>1e-8f)
                        Debug.Log(Tag+"Handle center "+side+" in view space "+best.Value.ToString("F4"));
                    handleCenter[side]=best.Value;
                }
            }
            catch (Exception e)
            {
                nextHandleScan=float.PositiveInfinity;
                Debug.LogWarning(Tag+"Using Beat Saber view anchors. "+e.Message);
            }
        }
    }
}
