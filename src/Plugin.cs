using System;
using System.Reflection;
using IPA;
using RootMotion.FinalIK;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Rycia.ExtendedTracking
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public sealed class Plugin
    {
        GameObject host;

        [OnStart]
        public void Start()
        {
            host = new GameObject("CustomAvatar Extended Tracker Support");
            Object.DontDestroyOnLoad(host);
            host.AddComponent<TrackerBridge>();
        }

        [OnExit]
        public void Exit()
        {
            if (host) Object.Destroy(host);
        }
    }

    public sealed class TrackerBridge : MonoBehaviour
    {
        const string Tag = "[ExtendedTrackers] ";
        const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        static readonly string[] Roles = { "LeftElbow", "RightElbow", "LeftKnee", "RightKnee", "Chest" };
        readonly InputAction[] tracked = new InputAction[Roles.Length];
        InputActionMap map;
        VRIK avatar;
        Transform origin;
        ExtraGoals driver;
        IKSolverVR solver;
        float next;
        int previous = -1;

        void Start()
        {
            map = new InputActionMap("CustomAvatarExtendedTrackerSupport");
            for (int i = 0; i < Roles.Length; i++)
            {
                tracked[i] = map.AddAction(Roles[i], InputActionType.Button,
                    "<XRTracker>{" + Roles[i] + "}/isTracked");
                // Already-tracked devices may never emit a new button press.
                tracked[i].wantsInitialStateCheck = true;
            }
            map.Enable();
        }

        void Update()
        {
            // Custom Avatars disables AvatarIK during calibration. Release our goals
            // while it owns the calibration pose and bind again when it resumes.
            if (avatar && origin && avatar.isActiveAndEnabled && avatar.solver == solver) return;
            if (driver != null) Detach();
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + .5f;
            try
            {
                foreach (var candidate in FindObjectsByType<VRIK>(FindObjectsSortMode.None))
                {
                    if (!candidate.isActiveAndEnabled || candidate.GetType().FullName != "CustomAvatar.Avatar.AvatarIK"
                        || candidate.solver == null || !candidate.solver.initiated) continue;
                    var type = candidate.GetType().Assembly.GetType("CustomAvatar.Tracking.TrackingRig");
                    if (type == null) continue;
                    var rig = FindFirstObjectByType(type);
                    if (!rig) continue;
                    var manager = type.GetField("_playerAvatarManager", Members)?.GetValue(rig);
                    var current = manager?.GetType().GetProperty("currentlySpawnedAvatar", Members)?.GetValue(manager);
                    var localIK = current?.GetType().GetProperty("ik", Members)?.GetValue(current) as VRIK;
                    if (localIK != candidate) continue;
                    origin = type.GetProperty("fullBodyTracking", Members)?.GetValue(rig) as Transform;
                    if (!origin) continue;
                    avatar = candidate;
                    solver = avatar.solver;
                    driver = new ExtraGoals(solver, avatar.references, transform);
                    solver.OnPreUpdate += Drive;
                    Debug.Log(Tag + "Attached to " + avatar.name);
                    return;
                }
            }
            catch (Exception e) { Fail(e); }
        }

        bool ReadPose(int i, out Vector3 point, out Quaternion rotation)
        {
            point = Vector3.zero;
            rotation = Quaternion.identity;
            if (!driver.Supports(i) || !tracked[i].IsPressed()) return false;
            // Never mix a position from one device with the tracking flag of another.
            var device = tracked[i].activeControl?.device as TrackedDevice;
            if (device == null || !device.added || !device.isTracked.isPressed) return false;
            int state = device.trackingState.ReadValue();
            if (i == 4)
            {
                if ((state & 2) == 0) return false; // InputTrackingState.Rotation
                var q = device.deviceRotation.ReadValue();
                if (!(Mathf.Abs(Quaternion.Dot(q, q) - 1) < .02f)) return false;
                rotation = origin.rotation * q;
                return true;
            }
            if ((state & 1) == 0) return false; // InputTrackingState.Position
            point = origin.TransformPoint(device.devicePosition.ReadValue());
            return avatar.references.pelvis && (point - avatar.references.pelvis.position).sqrMagnitude < 9;
        }

        void Drive()
        {
            if (!origin || !avatar || !avatar.isActiveAndEnabled) return;
            try
            {
                int active = 0;
                for (int i = 0; i < Roles.Length; i++)
                {
                    bool valid = ReadPose(i, out var point, out var rotation);
                    if (valid) active |= 1 << i;
                    driver.Tick(i, valid, point, rotation, Mathf.Min(.05f, Time.unscaledDeltaTime));
                }
                if (active == previous) return;
                previous = active;
                string list = "";
                for (int i = 0; i < Roles.Length; i++)
                    if ((active & (1 << i)) != 0) list += (list.Length == 0 ? "" : ", ") + Roles[i];
                Debug.Log(Tag + "Active extra roles: " + (active == 0 ? "none" : list));
            }
            catch (Exception e) { Fail(e); }
        }

        void Fail(Exception e)
        {
            Debug.LogException(e);
            enabled = false;
        }

        void Detach()
        {
            if (solver != null) solver.OnPreUpdate -= Drive;
            driver?.Dispose();
            driver = null;
            solver = null;
            avatar = null;
            previous = -1;
        }

        void OnDisable() { Detach(); }
        void OnDestroy() { map?.Dispose(); }
    }
}
