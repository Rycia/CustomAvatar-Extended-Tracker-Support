using System;
using System.IO;
using System.Reflection;
using IPA;
using RootMotion.FinalIK;
using UnityEngine;
#if !LEGACY_129
using UnityEngine.InputSystem;
#endif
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
            Menu.Install(host.AddComponent<TrackerBridge>());
        }
        [OnExit]
        public void Exit()
        {
            Menu.Remove();
            if (host) Object.Destroy(host);
        }
    }

    public sealed partial class TrackerBridge : MonoBehaviour
    {
        const string Tag = "[ExtendedTrackers] ";
        static readonly string[] Roles = { "LeftElbow", "RightElbow", "LeftKnee", "RightKnee", "Chest",
            "LeftShoulder", "RightShoulder", "Waist", "LeftFoot", "RightFoot", null, "Spine", "UpperChest", "LeftAnkle", "RightAnkle" };
        const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        static object Get(object o, string key)
        {
            var type = o.GetType();
            var property = type.GetProperty(key, Flags);
            if (property != null) return property.GetValue(o);
            var field = type.GetField(key, Flags) ?? throw new MissingMemberException(type.FullName, key);
            return field.GetValue(o);
        }
        static void Set(object o, string key, object value) =>
            (o.GetType().GetProperty(key, Flags) ?? throw new MissingMemberException(key)).SetValue(o, value);

        [Serializable]
        sealed class Data
        {
            public Options settings = new Options();
            public System.Collections.Generic.List<Profile> profiles = new System.Collections.Generic.List<Profile>();
        }
        Data data = new Data();
        string avatarKey;
        bool refreshBase;
        readonly Component[] baseNodes = new Component[3];

        internal bool AllowBase(int i, bool stock)
        {
            if (!options.Use(i)) return false;
            if (!avatar || previous < 0 || profile == null) return false;
            // Custom Avatars supplies the offset even with an empty calibration slot.
            var node = baseNodes[i - 7];
            return valid[i] && (profile.mask & 1 << i) != 0 && node;
        }

#if !LEGACY_129
        void DeviceChanged(InputDevice device, InputDeviceChange change)
        {
            if (device is TrackedDevice)
            {
                refreshBase = true;
                if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)
                    for (int i = 0; i < deviceId.Length; i++)
                        if (deviceId[i] == device.deviceId) deviceId[i] = 0;
            }
        }
#endif
        internal Options options => data.settings;
        static string FileName => Path.Combine(Application.dataPath, "..", "UserData", "ExtendedTrackers.json");
        internal Menu menu;
        Component rig;
#if !LEGACY_129
        object headNode;
#endif
        Transform head;
        Transform origin;
        VRIK avatar;
        IKSolverVR solver;
        ExtraGoals driver;
#if !LEGACY_129
        readonly InputAction[] actions = new InputAction[Sources.Length];
        InputActionMap map;
#endif
        readonly Pose[] raw = new Pose[Roles.Length];
        readonly bool[] valid = new bool[Roles.Length], seen = new bool[Roles.Length], rotated = new bool[Roles.Length], positioned = new bool[Roles.Length];
        readonly string[] state = new string[Roles.Length];
        readonly int[] deviceId = new int[Roles.Length];
        readonly float[] last = new float[Roles.Length];
        readonly Sample[] samples = new Sample[Roles.Length];
        readonly Quaternion[] alignment = new Quaternion[3];
        readonly bool[] aligned = new bool[3];
        float next, retry, logAfter;
        int previous = -1;
        string message = "Face forward and stand comfortably";
        bool visible => menu != null && menu.page && menu.page.activeInHierarchy;

        void Awake()
        {
            try
            {
                if (File.Exists(FileName))
                {
                    var loaded = Storage.Read<Data>(File.ReadAllText(FileName));
                    if (loaded?.settings != null && loaded.profiles != null)
                    {
                        Array.Resize(ref loaded.settings.mapping,Roles.Length);
                        loaded.profiles.RemoveAll(x => x == null || x.mount?.Length != 4 ||
                            (x.neutral?.Length!=13 && x.neutral?.Length!=Roles.Length) || x.shoulder?.Length!=2 || x.alignment?.Length != 3 || x.offsets?.Length != 4);
                        foreach(var saved in loaded.profiles)
                        {
                            Array.Resize(ref saved.neutral,Roles.Length);
                            Array.Resize(ref saved.physicalFoot,2);
                            Array.Resize(ref saved.ankleMount,2);
                        }
                        data = loaded;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning(Tag + e.Message); }
            for (int i = 0; i < samples.Length; i++) samples[i] = new Sample();
#if !LEGACY_129
            map = new InputActionMap("ExtendedTrackers");
            for (int i = 0; i < Sources.Length; i++)
            {
                if (i == 10) continue;
                actions[i] = map.AddAction(Sources[i], InputActionType.Button, "<XRTracker>{" + Sources[i] + "}/isTracked");
                actions[i].wantsInitialStateCheck = true;
            }
            BindCalibrationControls();
            map.Enable();
            InputSystem.onDeviceChange += DeviceChanged;
#endif
        }

        internal void Save()
        {
            try
            {
                var temp = FileName + ".tmp";
                File.WriteAllText(temp, Storage.Write(data));
                if (File.Exists(FileName)) File.Replace(temp, FileName, null);
                else File.Move(temp, FileName);
                refreshBase = true;
            }
            catch (Exception e) { Debug.LogWarning(Tag + e); message = "Could not save settings. Check log."; }
        }

        ForearmSkin forearmSkin;

#if !LEGACY_129
        // Tracking nodes changed from plain objects to MonoBehaviours.
        static Transform NodeTransform(object node) => node is Component c ? c.transform : (Transform)Get(node,"transform");

        Transform GripView(string name)
        {
            var node=Get(rig,name);
            // 5.4.1 exposes only the offset parent, intermediate versions
            // call it controllerOffset, and newer ones expose viewTransform.
            var type=node.GetType();
            var view=type.GetProperty("viewTransform",Flags) ?? type.GetProperty("controllerOffset",Flags);
            return view!=null ? (Transform)view.GetValue(node) : ((Transform)Get(rig,name+"Offset")).parent;
        }
#endif
        void Update()
        {
            body?.Restore();
            forearmSkin?.Reset();
            if (avatar && origin && avatar.isActiveAndEnabled && avatar.solver == solver && solver.initiated) return;
            if (driver != null) Detach();
            if (Time.unscaledTime < retry || Menu.Rig == null) return;
#if LEGACY_129
            if (Menu.Bridge!=this) return;
#endif
            retry = Time.unscaledTime + .5f;
            try
            {
#if !LEGACY_129
                rig = FindObjectOfType(Menu.Rig) as Component;
                if (!rig) return;
                object current = Get(Get(rig, "_playerAvatarManager"), "currentlySpawnedAvatar");
                if (!(current is Component player) || !player) return;
                var wrapper = Get(player, "ik") as Component;
#else
                var player = FindLegacyPlayer();
                if (!player) return;
                // 5.3.2 leaves the obsolete SpawnedAvatar.ik property unset.
                Component wrapper=player.GetComponent<CustomAvatar.Avatar.AvatarIK>();
#endif
                if (!wrapper) return;
                // Older Custom Avatars wraps a separate VRIK instance.
                var ik = wrapper as VRIK ?? Get(wrapper,"_vrik") as VRIK;
                if (!ik || !ik.isActiveAndEnabled || ik.solver == null || !ik.solver.initiated) return;
#if !LEGACY_129
                origin = (Transform)Get(rig, "fullBodyTracking");
                headNode = Get(rig,"head");
                head = NodeTransform(headNode);
#else
                BindLegacy(player,wrapper);
#endif
                if (!origin || !head) return;
                avatar = ik;
                solver = ik.solver;
                driver = new ExtraGoals(solver, avatar.references, transform);
#if !LEGACY_129
                var manager=Get(rig,"_playerAvatarManager");
                avatarKey = manager.GetType().GetProperty("currentAvatarFileName",Flags)?.GetValue(manager) as string
                    ?? Get(Get(player,"prefab"),"fileName") as string ?? avatar.name;
                baseNodes[0] = NodeTransform(Get(rig,"pelvis"));
                baseNodes[1] = NodeTransform(Get(rig,"leftFoot"));
                baseNodes[2] = NodeTransform(Get(rig,"rightFoot"));
#else
                avatarKey=player.prefab.fileName;
#endif
                refreshBase = true;
                body = new Body(avatar.references,player.GetComponentInChildren<Animator>(true));
                ReadAvatarPose((CustomAvatar.Avatar.SpawnedAvatar)player);
                forearmSkin=new ForearmSkin();
                forearmSkin.Attach(avatar.references);
                body.Twist=forearmSkin;
#if !LEGACY_129
                leftGrip = GripView("leftHand");
                rightGrip = GripView("rightHand");
                leftController=leftGrip.GetComponentInParent<VRController>();
                rightController=rightGrip.GetComponentInParent<VRController>();
#else
                FindControllers();
#endif
                LogControllerBindings();
                nextHandleScan=0;
                gripSamples[0]=gripSamples[1]=0;
                Array.Clear(handleCenter,0,handleCenter.Length);
                profile = data.profiles.Find(x => x != null && x.avatar == avatarKey);
                if (profile==null) message="Calibrate in a T-pose to enable body tracking";
                if (profile?.mount?.Length == 4 && profile.alignment?.Length == 3)
                {
                    if (profile.height > .45f && profile.height < 2.7f && profile.offsets?.Length == 4)
                        CommitBase(profile);
                    message = "Saved calibration loaded";
                    for (int i = 0; i < 4; i++) driver.SetMount(i, profile.mount[i]);
                    for (int i = 4; i < 7; i++)
                        if ((profile.mask & 1 << i) != 0) Align(i, profile.alignment[i - 4]);
                }
                WatchOrigin();
                solver.OnPreUpdate += Drive;
                solver.OnPostUpdate += Finish;
                Debug.Log(Tag + "Attached to " + avatar.name);
            }
            catch (Exception e) { Failed(e); }
        }

        void Align(int i, Quaternion q)
        {
            if (!(Mathf.Abs(Quaternion.Dot(q, q) - 1) < .02f)) return;
            alignment[i - 4] = q;
            aligned[i - 4] = true;
            if (i == 4) driver.SetNeutral(q);
        }

        string Read(int i)
        {
            if (!options.Use(i)) return "Off";
            if (i < 5 && !driver.Supports(i) || i >= 4 && i <= 6 && !driver.Supports(4) ||
                (i==11 || i==12) && !driver.Supports(4) || i == 7 && !avatar.references.pelvis || (i == 8 || i==13) && !avatar.references.leftFoot ||
                (i == 9 || i==14) && !avatar.references.rightFoot) return "No bone";
            int source=SourceIndex(i);
            if (source==-1) return "Reassigned";
#if !LEGACY_129
            var action=source>=0 ? actions[source] : actions[i];
#endif
            bool serial=source==-2;
            var chosen=serial ? options.mapping[i].Substring(DevicePrefix.Length) : null;
            if(serial) steam.requested=true;
            if(!serial && steam.Claimed(source,options.mapping)) return "Reassigned";
#if !LEGACY_129
            if (!serial && action.controls.Count > 0) seen[i] = true;
            // Poll resolved controls. A tracker can already be active when bound
            // and never generate a button press after a reconnect.
            TrackedDevice d = null;
            var controls = action.controls;
            for (int k = 0; !serial && k < controls.Count; k++)
            {
                if (!(controls[k].device is TrackedDevice candidate) || !candidate.added ||
                    !candidate.isTracked.isPressed) continue;
                if (d != null && d != candidate) return "Duplicate";
                d = candidate;
            }
            bool hasControls=action.controls.Count>0;
#else
            const bool hasControls=false;
#endif
            int id,flags;
            Vector3 p;
            Quaternion q;
#if !LEGACY_129
            if (d == null)
#endif
            {
                id=-1-i;
                if (!steam.TryRead(source,chosen,out var pose)
#if LEGACY_129
                    && !ReadLegacyBase(source,out pose)
#endif
                    )
                {
                    int side=source==13 || source==14 ? source-13 : source>=0 && Sources[source]=="LeftLowerLeg" ? 0 :
                        source>=0 && Sources[source]=="RightLowerLeg" ? 1 : -1;
                    int alias=side<0 ? -1 : Array.IndexOf(Sources,side==0?"LeftLowerLeg":"RightLowerLeg");
                    bool automatic=source==i && string.IsNullOrEmpty(options.mapping[i]);
                    if (side<0 || (automatic && (Array.IndexOf(options.mapping,Sources[alias])>=0 || steam.Claimed(alias,options.mapping))))
                        return serial || hasControls ? "No signal" : seen[i] ? "Lost" : "Unassigned";
                    if (!automatic || !steam.TryRead(alias,null,out pose))
                    {
                        if (!slime.TryAnkle(side,out pose)) return hasControls ? "No signal" : seen[i] ? "Lost" : "Unassigned";
                        id=-100-i;
                    }
                }
                p=pose.position; q=pose.rotation; flags=3; seen[i]=true;
            }
#if !LEGACY_129
            else
            {
                flags=d.trackingState.ReadValue(); p=d.devicePosition.ReadValue();
                q=d.deviceRotation.ReadValue(); id=d.deviceId;
            }
#endif
            bool allowRotationOnly = (i >= 4 && i <= 6) || i>10;
            rotated[i] = (flags & 2) != 0 && Mathf.Abs(Quaternion.Dot(q, q) - 1) < .02f;
            positioned[i] = (flags & 1) != 0 && (p - raw[10].position).sqrMagnitude < 10;
            if ((!allowRotationOnly && !positioned[i]) || (i >= 4 && !rotated[i])) return "Invalid pose";
            if (!rotated[i]) q = Quaternion.identity;
            if (!positioned[i]) p = Vector3.zero;
            float now = Time.unscaledTime;
            if (deviceId[i] == id && now - last[i] < .12f &&
                ((p - raw[i].position).sqrMagnitude > .36f || Quaternion.Angle(q, raw[i].rotation) > 100))
                return "Jump";
            deviceId[i] = id;
            last[i] = now;
            raw[i] = new Pose(p, q);
            valid[i] = true;
            if (profile==null || ((i>=7 && i<=9 || i>=13) && (profile.mask & 1<<i)==0)) return "Calibrate";
            if (i >= 7 && i<=9 && !(i == 7 ? solver.spine.pelvisTarget : i == 8 ? solver.leftLeg?.target : solver.rightLeg?.target))
                return "Not bound";
            return id<=-100 ? "SlimeVR" : id<0 ? "SteamVR" : "Tracked";
        }

        void Drive()
        {
            if (!origin || !head || !avatar || !avatar.isActiveAndEnabled) return;
            try
            {
                int mask = 0;
                float dt = Mathf.Min(.05f, Time.unscaledDeltaTime);
                driver.Arms = Mathf.Clamp01(options.arms / 100);
                driver.Legs = Mathf.Clamp01(options.legs / 100);
                driver.Chest = Mathf.Clamp01(options.chest / 100);
                driver.Adaptive = options.adaptive;
#if !LEGACY_129
                raw[10] = new Pose(head.transform.localPosition, head.transform.localRotation);
                steam.Poll(raw[10], Sources, actions);
#else
                ReadLegacyHead();
                steam.Poll(raw[10], Sources);
#endif
                slime.Poll(raw[10],options.fbt);
                for (int i = 0; i < Roles.Length; i++)
                {
                    if (i==10) continue;
                    valid[i] = false;
                    state[i] = Read(i);
                    if (valid[i]) mask |= 1 << i;
                    if (i>=7 && i<=9 && valid[i] && profile!=null && (profile.mask & 1<<i)!=0)
#if !LEGACY_129
                        baseNodes[i-7].transform.SetLocalPositionAndRotation(raw[i].position, raw[i].rotation);
#else
                        PlaceLegacyBase(i,raw[i].rotation);
#endif
                }
                CheckFootSignals();
                // Finish owns the constrained elbow solution. Feeding the same
                // noisy elbow position to FinalIK first can invert forearm roll.
                driver.PelvisFrame=Facing(7);
                if(driver.PelvisFrame is Quaternion belt && (Facing(4) ?? Facing(12)) is Quaternion torso)
                {
                    var corrected=Body.Reclined(belt,torso);
                    driver.PelvisFrame=corrected;
#if !LEGACY_129
                    if(baseNodes[0]) baseNodes[0].transform.rotation=corrected*Quaternion.Inverse(profile.neutral[7]);
#else
                    PlaceLegacyBase(7,Quaternion.Inverse(origin.rotation)*corrected*Quaternion.Inverse(profile.neutral[7]));
#endif
                }
                if (profile!=null) DriveTorso(dt);
                RefreshHandles();
                if (previous == mask) return;
                if (previous < 0 || ((previous ^ mask) & 0x380) != 0) refreshBase = true;
                previous = mask;
                string names = "";
                for (int i = 0; i < Roles.Length; i++)
                    if (valid[i]) names += (names.Length == 0 ? "" : ", ") + Roles[i];
                Debug.Log(Tag + "Tracked roles: " + (mask == 0 ? "none" : names));
            }
            catch (Exception e) { Failed(e); }
        }

        void DriveTorso(float dt)
        {
            var flat = Vector3.ProjectOnPlane(raw[10].forward, Vector3.up);
            if (Facing(4).HasValue || Facing(12).HasValue)
            {
                driver.SetNeutral(Quaternion.identity);
                driver.Tick(4,true,Vector3.zero,(Facing(4) ?? Facing(12)).Value,dt);
                return;
            }
            Quaternion combined = Quaternion.identity;
            int count = 0;
            for (int i = 4; i <= 6; i++)
            {
                if (!valid[i]) { samples[i].Clear(); continue; }
                if (!aligned[i - 4])
                {
                    if (flat.sqrMagnitude < .1f) continue;
                    samples[i].Push(raw[i], dt);
                    if (!samples[i].Ready) { state[i] = "Hold still"; continue; }
                    Align(i, Quaternion.Inverse(samples[i].mean.rotation) * Quaternion.LookRotation(flat));
                }
                var facing = raw[i].rotation * alignment[i - 4];
                int importance = i == 4 ? 4 : 1;
                count += importance;
                combined = Quaternion.Slerp(combined, facing, (float)importance / count);
            }
            // Shoulders are independent orientation cues for the upper torso.
            if (count > 0) driver.SetNeutral(Quaternion.identity);
            driver.Tick(4, count > 0, Vector3.zero, origin.rotation * combined, dt);
        }

        void Failed(Exception error)
        {
            if (Time.unscaledTime >= logAfter)
            {
                Debug.LogWarning(Tag + "Retrying after tracking error. " + error);
                logAfter = Time.unscaledTime + 10;
            }
            retry = Time.unscaledTime + 2;
            Detach();
        }

        void Detach()
        {
            UnwatchOrigin();
#if LEGACY_129
            ReleaseLegacy();
#endif
            if (solver != null) { solver.OnPreUpdate -= Drive; solver.OnPostUpdate -= Finish; }
            body?.Restore();
            forearmSkin?.Dispose();
            forearmSkin=null;
            body=null;
            profile=null;
            driver?.Dispose();
            driver = null;
            solver = null;
            avatar = null;
            previous = -1;
            Array.Clear(aligned, 0, aligned.Length);
            Array.Clear(valid, 0, valid.Length);
            foreach (var sample in samples) sample.Clear();
            capturing = false;
            message = "Face forward and stand comfortably";
            HidePoints();
        }

        void OnDisable() { slime.Dispose(); Detach(); }
        void OnDestroy()
        {
            slime.Dispose();
            steam.Dispose();
#if !LEGACY_129
            InputSystem.onDeviceChange -= DeviceChanged;
            map?.Dispose();
#endif
            DestroyPoints();
        }
    }
}
