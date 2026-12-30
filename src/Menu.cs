using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using Component = UnityEngine.Component;
using System.IO;
using System.Reflection;
using BeatSaberMarkupLanguage.Attributes;
using CustomAvatar.UI;
using CustomAvatar.Tracking;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rycia.ExtendedTracking
{
    internal sealed class Menu : IAvatarsMenuTab, INotifyPropertyChanged
    {
        internal static TrackerBridge Bridge;
        static Harmony patches;
        internal static readonly Assembly Api = typeof(IAvatarsMenuTab).Assembly;
#if !LEGACY_129
        internal static readonly Type Rig = Api.GetType("CustomAvatar.Tracking.TrackingRig");
        internal static readonly Type Panel = Api.GetType("CustomAvatar.UI.SettingsViewController");
        internal static readonly MethodInfo RefreshNodes = Rig==null ? null :
            (Rig.GetMethod("UpdateNodeStates",BindingFlags.NonPublic|BindingFlags.Instance) ??
             Rig.GetMethod("UpdateActiveTransforms",BindingFlags.NonPublic|BindingFlags.Instance));
#else
        internal static readonly Type Panel = Api.GetType("CustomAvatar.UI.SettingsViewController");
        internal static readonly Type Rig = typeof(CustomAvatar.Avatar.AvatarIK);
        internal static readonly MethodInfo RefreshNodes = AccessTools.DeclaredMethod(Rig,"UpdateSolverTargets");
#endif
        public string name => "Tracking";
        public object host => this;
        public string GetContent()
        {
            using var sr = new StreamReader(typeof(Menu).Assembly.GetManifestResourceStream("Rycia.ExtendedTracking.Menu.bsml"));
            return sr.ReadToEnd();
        }

        internal static void Install(TrackerBridge bridge)
        {
            Bridge = bridge;
            patches = new Harmony("Rycia.ExtendedTracking");
            try
            {
#if !LEGACY_129
                var input = Api.GetType("CustomAvatar.Player.VRPlayerInput", true);
                if (Rig == null || Panel == null || AccessTools.Property(Rig, "calibrationMode") == null ||
                    RefreshNodes == null || AccessTools.Field(Panel, "_avatarsMenuTabs") == null)
                    throw new MissingMemberException("Unsupported Custom Avatars layout");
                if (RefreshNodes.Name=="UpdateActiveTransforms")
                    patches.Patch(AccessTools.DeclaredMethod(typeof(CustomAvatar.Avatar.AvatarSpawner),"SpawnAvatar"),
                        postfix: new HarmonyMethod(typeof(TrackerBridge),nameof(TrackerBridge.RememberPose)));
                patches.Patch(AccessTools.DeclaredMethod(input, "TryGetTransform"),
                    postfix: new HarmonyMethod(typeof(Menu), nameof(Filter)));
#else
                var input = Api.GetType("CustomAvatar.Player.VRPlayerInputInternal",true);
                if (Panel==null || RefreshNodes==null || AccessTools.Field(Panel,"_avatarsMenuTabs")==null)
                    throw new MissingMemberException("Unsupported Custom Avatars layout");
                patches.Patch(AccessTools.DeclaredMethod(typeof(CustomAvatar.Avatar.AvatarSpawner),"SpawnAvatar",
                    new[]{typeof(CustomAvatar.Avatar.AvatarPrefab),typeof(IAvatarInput),typeof(Transform)}),
                    postfix:new HarmonyMethod(typeof(TrackerBridge),nameof(TrackerBridge.RememberPose)));
                patches.Patch(AccessTools.DeclaredMethod(input,"TryGetPose"),
                    prefix:new HarmonyMethod(typeof(TrackerBridge),nameof(TrackerBridge.LegacyPose)));
#endif
                patches.Patch(AccessTools.DeclaredMethod(Panel, "DidActivate"),
                    prefix: new HarmonyMethod(typeof(Menu), nameof(AddTab)));
            }
            catch (Exception error)
            {
                Debug.LogWarning("[ExtendedTrackers] Keeping stock calibration. " + error);
                Remove();
            }
        }

        internal static void Remove()
        {
            patches?.UnpatchSelf();
            Bridge = null;
        }

        static void Filter(DeviceUse __0, ref bool __result)
        {
            if (!Bridge) return;
            int i = __0 == DeviceUse.Waist ? 7 : __0 == DeviceUse.LeftFoot ? 8 : __0 == DeviceUse.RightFoot ? 9 : -1;
            if (i >= 0) __result = Bridge.AllowBase(i, __result);
        }

        static void AddTab(Component __instance, bool __0)
        {
            if (!__0 || !Bridge) return;
            try
            {
                var tabs = (IList)AccessTools.Field(Panel, "_avatarsMenuTabs").GetValue(__instance);
                var menu = new Menu { panel = __instance };
                tabs.Insert(0, menu);
            }
            catch (Exception error) { Debug.LogWarning("[ExtendedTrackers] Cannot add FBT tab. " + error); }
        }

        Component panel;
        internal GameObject page;
        public event PropertyChangedEventHandler PropertyChanged;
        public string Message { get; private set; } = "Face forward and stand comfortably";
        public string Status { get; private set; } = "Checking trackers";

        [UIAction("#post-parse")]
        void Loaded()
        {
            // Only hide the original rows after the replacement UI parsed successfully.
            var tabs = (Array)AccessTools.Field(Panel, "additionalMenuTabs").GetValue(panel);
            object item = tabs.GetValue(0);
            page = (GameObject)AccessTools.Field(item.GetType(), "gameObject").GetValue(item);
            Bridge.menu = this;
            foreach (var label in panel.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label.transform.IsChildOf(page.transform)) continue;
#if LEGACY_129
                if (label.text=="Automatic Calibration" || label.text=="Pelvis Offset" ||
                    label.text=="Foot Offset" || label.text=="Waist Tracker Position" ||
                    label.text=="Calibrate FBT on start" || label.text=="Bypass calibration" ||
                    label.text=="Use automatic calibration")
                {
                    var row=label.transform.parent;
                    if(row && row.GetComponentsInChildren<TMP_Text>(true).Length<=4)
                        row.gameObject.SetActive(false);
                }
#endif
                if (label.text == "Automatic Calibration (beta)") label.gameObject.SetActive(false);
                if (label.text == "Calibration Mode")
                {
                    var row = label.transform.parent;
                    if (row && row.name.IndexOf("Dropdown", StringComparison.OrdinalIgnoreCase) >= 0)
                        row.gameObject.SetActive(false);
                }
                if (label.text != "Calibrate" && label.text != "Recalibrate") continue;
                var button = Array.Find(label.GetComponentsInParent<Button>(true),b=>b);
                if (!button) continue;
                var buttons = button.transform.parent;
                if (!buttons || buttons.GetComponentsInChildren<Button>(true).Length != 2) continue;
                int index = buttons.GetSiblingIndex();
                if (index > 0)
                {
                    var hint = buttons.parent.GetChild(index - 1);
                    if (hint.GetComponentsInChildren<TMP_Text>(true).Length == 3) hint.gameObject.SetActive(false);
                }
                buttons.gameObject.SetActive(false);
            }
            Debug.Log("[ExtendedTrackers] Full Body Tracking tab ready");
        }

        internal void Refresh(string message, string status)
        {
            if (Message != message) { Message = message; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Message))); }
            if (Status != status) { Status = status; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status))); }
        }

        public void Begin() => Bridge.Begin();
        public void Cancel() => Bridge.Cancel();
        public void ResetPose() => Bridge.ResetPose();
        Options O => Bridge.options;
        string destination="LeftElbow";
        string selection;
        // BSML 1.6 casts dropdown options directly to List<object>.
        public List<object> Destinations { get; } = new List<object>(TrackerBridge.Targets);
        public string Destination
        {
            get => destination;
            set { destination=value; selection=null; Changed(); }
        }
        public string Choice => selection ?? Bridge.Mapping(destination);
        void Changed() => PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Choice)));
        public void PrevSource() => Cycle(-1);
        public void NextSource() => Cycle(1);
        void Cycle(int delta)
        {
            var list=Bridge.Candidates();
            int pos=Math.Max(0,list.IndexOf(Choice));
            selection=list[(pos+delta+list.Count)%list.Count];
            Changed();
        }
        public void UseSource()
        {
            Bridge.Assign(destination,Choice);
            selection=null;
            Changed();
        }
        public void AutoSource()
        {
            Bridge.Assign(destination,TrackerBridge.Automatic);
            selection=null;
            Changed();
        }
        public List<object> Styles { get; } = new List<object> { "5 second timer", "One-hand trigger", "Two-hand trigger" };
        public string Style
        {
            get => (string)Styles[Mathf.Clamp(O.style,0,2)];
            set
            {
                int style=Styles.IndexOf(value);
                if (style<0 || style==O.style) return;
                O.style=style;
                Bridge.Cancel();
                Bridge.Save();
                Debug.Log("[ExtendedTrackers] Calibration style "+style);
            }
        }
        public float HipShift
        {
            get => O.hipShift;
            set { O.hipShift = Mathf.Clamp(value,0,100); Bridge.Save(); }
        }
        public float ShoulderStrength
        {
            get => O.shoulders ? O.shoulderStrength : 0;
            set
            {
                O.shoulderStrength = Mathf.Clamp(value,0,100);
                O.shoulders = O.shoulderStrength > 0;
                Bridge.Save();
            }
        }
        public float ArmCm { get => O.armCm; set { O.armCm = value; Bridge.Save(); } }
        public float LegCm { get => O.legCm; set { O.legCm = value; Bridge.Save(); } }
        public float HeightCm { get => O.heightCm; set { O.heightCm = value; Bridge.ApplyHeight(); Bridge.Save(); } }
        public bool Role11 { get => IsOn(11); set => Toggle(11, value); }
        public bool Role13 { get => IsOn(13); set => Toggle(13, value); }
        public bool Role14 { get => IsOn(14); set => Toggle(14, value); }
        public bool Role12 { get => IsOn(12); set => Toggle(12, value); }
        public bool Master { get => O.fbt; set { O.fbt = value; Bridge.Cancel(); Bridge.Save(); } }
        public bool EmulatedLegs { get => O.emulatedLegs; set { O.emulatedLegs = value; Bridge.Save(); } }
        public bool EmulatedElbows { get => O.emulatedElbows; set { O.emulatedElbows = value; Bridge.Save(); } }
        public bool Markers { get => O.markers; set { O.markers = value; Bridge.Save(); } }
        public bool Enabled { get => O.enabled; set { O.enabled = value; Bridge.Save(); } }
        public bool Adaptive { get => O.adaptive; set { O.adaptive = value; Bridge.Save(); } }
        public float Arms { get => O.arms; set { O.arms = value; Bridge.Save(); } }
        public float Legs { get => O.legs; set { O.legs = value; Bridge.Save(); } }
        public float Torso { get => O.chest; set { O.chest = value; Bridge.Save(); } }

        bool IsOn(int i) => (O.disabled & (1 << i)) == 0;
        void Toggle(int i, bool on)
        {
            O.disabled = on ? O.disabled & ~(1 << i) : O.disabled | (1 << i);
            Bridge.Save();
        }
        public bool Role0 { get => IsOn(0); set => Toggle(0, value); }
        public bool Role1 { get => IsOn(1); set => Toggle(1, value); }
        public bool Role2 { get => IsOn(2); set => Toggle(2, value); }
        public bool Role3 { get => IsOn(3); set => Toggle(3, value); }
        public bool Role4 { get => IsOn(4); set => Toggle(4, value); }
        public bool Role5 { get => IsOn(5); set => Toggle(5, value); }
        public bool Role6 { get => IsOn(6); set => Toggle(6, value); }
        public bool Role7 { get => IsOn(7); set => Toggle(7, value); }
        public bool Role8 { get => IsOn(8); set => Toggle(8, value); }
        public bool Role9 { get => IsOn(9); set => Toggle(9, value); }
    }
}
