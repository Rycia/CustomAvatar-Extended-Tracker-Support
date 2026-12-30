using System;
using UnityEngine;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
        bool capturing;
        float starts;
        int required;
        readonly Sample[] capture = new Sample[19]; // roles, grips, physical foot rotations
        StartGate gate;
        bool waiting;
        int lastButtons,buttonEvents;
        static readonly int MirrorLayer=(int)(typeof(CustomAvatar.Avatar.AvatarLayers).GetField("kMirror")?.GetValue(null)
            ?? CustomAvatar.Avatar.AvatarLayers.kOnlyInThirdPerson);
#if !LEGACY_129
        static readonly string[] Keys = { "waist", "leftFoot", "rightFoot", "head" };
#endif

        internal void Begin()
        {
            if (!avatar || previous < 0) { message = "No active body trackers"; return; }
            required = options.fbt ? previous : 0;
            for (int i = 0; i < capture.Length; i++) capture[i] = new Sample();
            capturing = true;
            starts = Time.unscaledTime;
            gate=new StartGate();
            waiting=true;
            lastButtons=-1;
            buttonEvents=0;
            Debug.Log(Tag+"Calibration armed, mode="+options.style);
            message = "Stand straight and look forward";
        }

        internal void Cancel()
        {
            if (!capturing) return;
            capturing = false;
            message = "Cancelled. Previous pose kept.";
        }

#if !LEGACY_129
        bool HeadTracked => (bool)Get(headNode,"isTracking");
        float EyeHeight => (float)Get(rig,"eyeHeight");
        object Settings => Get(rig,"_settings");
        void SetMode(string mode) => Set(rig, "calibrationMode", Enum.Parse(Get(rig, "calibrationMode").GetType(), mode));
#else
        bool HeadTracked => legacyHeadTracked;
        float EyeHeight => raw[10].position.y;
        object Settings => Get(legacyInput,"_settings");
#endif

        internal void ResetPose()
        {
            if (!avatar) return;
            Cancel();
            try
            {
                profile=null;
#if !LEGACY_129
                SetMode("None");
#else
                refreshBase=true;
#endif
                data.profiles.RemoveAll(x => x.avatar == avatarKey);
                Save();
                Detach();
                message = "Reset. Stand forward to realign.";
            }
            catch (Exception error) { Failed(error); }
        }

        void Capture()
        {
            float elapsed = Time.unscaledTime - starts;
            if (waiting)
            {
                message = options.style==0 ? "T-pose in " + Mathf.Max(0,Mathf.CeilToInt(5-elapsed)) :
                    options.style==1 ? "T-pose. Squeeze either grip or trigger" : "T-pose. Squeeze both hands";
                int buttons=options.style==0 ? 0 : ReadButtons();
                if (buttons!=lastButtons && options.style!=0 && buttonEvents<16)
                {
                    lastButtons=buttons;
                    buttonEvents++;
                    Debug.Log(Tag+"Calibration buttons "+buttons+" (L trigger/grip 1/2, R 4/8)");
                }
                if (!gate.Start(options.style,buttons,elapsed))
                {
                    if (buttons!=0 && gate.Active==0) message="Release, then squeeze grip or trigger";
                    else if (options.style==2 && gate.Active!=0)
                        message=(gate.Active&3)!=0 ? "Left ready. Squeeze right too" : "Right ready. Squeeze left too";
                    return;
                }
                Debug.Log(Tag+"Calibration started, mode="+options.style+" controls="+gate.Active);
                waiting=false;
                starts=Time.unscaledTime;
                elapsed=0;
            }
            if (elapsed > 10)
            {
                capturing = false;
                Debug.Log(Tag+"Calibration timed out waiting for a stable pose");
                message = "Unstable pose. Try again.";
                return;
            }
            if ((previous & required) != required || !HeadTracked ||
                Vector3.ProjectOnPlane(raw[10].forward, Vector3.up).sqrMagnitude < .5f)
            {
                foreach (var sample in capture) sample.Clear();
                message = "Check signals and look forward";
                return;
            }

            bool hands=leftGrip && rightGrip && solver.leftArm.target && solver.rightArm.target;
            if (hands)
            {
                capture[15].Push(new Pose(GripPoint(0),Quaternion.identity),Time.unscaledDeltaTime);
                capture[16].Push(new Pose(GripPoint(1),Quaternion.identity),Time.unscaledDeltaTime);
            }
            for(int side=0;side<2;side++)
            {
                var sample=capture[17+side];
                if(PhysicalFoot(side) is Quaternion rotation)
                    sample.Push(new Pose(Vector3.zero,rotation),Time.unscaledDeltaTime);
                else sample.Clear();
            }
            float shortest = 1;
            bool ready = !hands || (capture[15].Ready && capture[16].Ready);
            for (int i = 0; i < Roles.Length; i++)
            {
                if (i != 10 && (required & 1 << i) == 0) continue;
                capture[i].Push(raw[i], Time.unscaledDeltaTime);
                ready &= capture[i].Ready;
                shortest = Mathf.Min(shortest, capture[i].seconds);
            }
            message = "Hold still   " + Mathf.Min(100, Mathf.RoundToInt(100 * shortest / .55f)) + "%";
            if (!ready) return;
            capturing = false;
            var h = capture[10].mean;
            float height = EyeHeight + h.position.y - raw[10].position.y;
            // With both virtual feet, a shared vertical playspace shift cancels.
            // Ignore asymmetric feet and implausible floor estimates.
            if ((required & 0x300)==0x300)
                height=Sample.EyeHeight(h.position.y,height,capture[8].mean.position.y,capture[9].mean.position.y);
            if (!(height > .45f && height < 2.7f)) { message = "Check floor height and retry"; return; }
            // Keep offsets for trackers that are currently powered off.
            var prior = data.profiles.Find(x => x.avatar == avatarKey);
            var result = prior == null ? new Profile { avatar = avatarKey } :
                Storage.Read<Profile>(Storage.Write(prior));
            result.mask |= required;
            var facing = Quaternion.LookRotation(Vector3.ProjectOnPlane(h.forward, Vector3.up));
            if (hands)
            {
                var delta=capture[16].mean.position-capture[15].mean.position;
                float span=Vector3.Dot(delta,Flat(head.transform.rotation)*Vector3.right);
                if (span>body.ArmSpan*.67f && Mathf.Abs(delta.y)<.2f)
                {
                    result.span=span;
                    float width=body.Width*2;
                    float heightRatio=height/Mathf.Max(.4f,(float)Get(Get(Settings,"playerEyeHeight"),"value"));
                    result.armFactor=Mathf.Clamp((span/heightRatio-width-.12f)/Mathf.Max(.1f,body.ArmSpan-width),.8f,1.25f);
                }
                else { message="Spread arms horizontally. Retry."; return; }
            }
            for (int i=0;i<Roles.Length;i++)
                if ((required & 1<<i)!=0 && rotated[i])
                    result.neutral[i]=Quaternion.Inverse(capture[i].mean.rotation)*facing;
            for(int i=5;i<=6;i++)
                if ((required & 1<<i)!=0 && positioned[i])
                    result.shoulder[i-5]=Quaternion.Inverse(facing)*(capture[i].mean.position-h.position);
            for (int i = 4; i <= 6; i++)
                if ((required & 1 << i) != 0) result.alignment[i - 4] = Quaternion.Inverse(capture[i].mean.rotation) * facing;

            // Measure strap offsets from head-relative T-pose landmarks.
            for (int i = 0; i < 4; i++)
            {
                if ((required & 1 << i) == 0 || !rotated[i]) continue;
                var sensor = capture[i].mean;
                result.mount[i] = Vector3.zero;
                Vector3 delta = Reference(i,result) - origin.TransformPoint(sensor.position);
                if (delta.sqrMagnitude < .09f)
                    result.mount[i] = Quaternion.Inverse(origin.rotation * sensor.rotation) * Vector3.ClampMagnitude(delta, .14f);
            }
            for(int side=0;side<2;side++)
            {
                if((required & (1<<(8+side)))!=0)
                {
                    var foot=capture[17+side];
                    result.physicalFoot[side]=foot.count>0 ? Quaternion.Inverse(foot.mean.rotation)*facing : default;
                }
                int i=13+side;
                if((required & (1<<i))==0) continue;
                result.ankleMount[side]=Vector3.zero;
                // Slime provides the joint itself. A strapped Vive tracker
                // needs a local offset to the ankle that turns with the shin.
                if(positioned[i] && deviceId[i]>-100)
                {
                    var ankle=capture[i].mean;
                    var delta=Reference(i,result)-origin.TransformPoint(ankle.position);
                    result.ankleMount[side]=Quaternion.Inverse(origin.rotation*ankle.rotation)*Vector3.ClampMagnitude(delta,.15f);
                }
            }
            result.height = height;
            for (int i = 7; i <= 10; i++)
                if (i == 10 || (required & 1 << i) != 0)
                    result.offsets[i - 7] = Sample.BaseOffset(i, capture[i].mean, h, height);
            CommitBase(result);
            data.profiles.RemoveAll(x => x.avatar == avatarKey);
            data.profiles.Add(result);
            profile=result;
            refreshBase=true;
            for (int i = 0; i < 4; i++) driver.SetMount(i, result.mount[i]);
            for (int i = 4; i <= 6; i++)
                if ((required & 1 << i) != 0) Align(i, result.alignment[i - 4]);
            message = "Calibrated. Move to check the mirror.";
            Save();
            Debug.Log(Tag + "Calibrated mask " + required + $", physical foot samples {capture[17].count}/{capture[18].count}");
        }

        void CommitBase(Profile profile)
        {
#if !LEGACY_129
            // Preserve calibration for absent roles and all saved manual poses.
            object store = Get(Get(rig, "_calibrationData"), "automaticCalibration");
            object eye = Get(Get(rig, "_settings"), "playerEyeHeight");
            object oldHeight = Get(eye, "value"), oldMode = Get(rig, "calibrationMode");
            var old = Array.ConvertAll(Keys, key => Get(store, key));
            try
            {
                for (int i = 7; i <= 10; i++)
                    if (i == 10 || (profile.mask & 1 << i) != 0)
                        Set(store, Keys[i - 7], profile.offsets[i - 7]);
                Set(eye, "value", Mathf.Clamp(profile.height+options.heightCm*.01f,.45f,2.7f));
                SetMode("Automatic");
            }
            catch
            {
                for (int i = 0; i < 4; i++) Set(store, Keys[i], old[i]);
                Set(eye, "value", oldHeight);
                Set(rig, "calibrationMode", oldMode);
                throw;
            }
#else
            // The 5.3 input adapter consumes offsets directly. Leave the
            // user's original automatic and manual calibration data intact.
            Set(Get(Settings,"playerEyeHeight"),"value",Mathf.Clamp(profile.height+options.heightCm*.01f,.45f,2.7f));
            refreshBase=true;
#endif
        }

        void LateUpdate()
        {
            if (refreshBase && rig && avatar && previous >= 0)
            {
                refreshBase = false;
#if !LEGACY_129
                try { Menu.RefreshNodes.Invoke(rig, null); }
#else
                try { Menu.RefreshNodes.Invoke(legacyIK, null); }
#endif
                catch (Exception error) { Failed(error); return; }
            }
            if (!visible)
            {
                Cancel();
                HidePoints();
                return;
            }
            try
            {
                if (capturing && avatar) Capture();
                if (avatar && capturing) DrawPoints();
                else if (!avatar || !options.markers) HidePoints();
                if (Time.unscaledTime < next) return;
                next = Time.unscaledTime + .1f;
                string status = "";
                int count = 0;
                if (avatar)
                {
                    for (int i = 0; i < Roles.Length; i++) if (valid[i]) count++;
                    status = "Body trackers   " + count + " active\n" +
                        "Waist   " + state[7] + "      Chest   " + state[4] + "\n" +
                        "Feet   L " + state[8] + "   R " + state[9] + "\n" +
                        "Ankles   L " + state[13] + "   R " + state[14] + "\n" +
                        "Knees   L " + state[2] + "   R " + state[3] + "\n" +
                        "Elbows   L " + state[0] + "   R " + state[1] + "\n" +
                        "Shoulders   L " + state[5] + "   R " + state[6] + "\n" +
                        "Spine " + state[11] + "    Upper " + state[12] + "\n" +
                        (profile==null ? "Calibrate in a T-pose" : $"Eyes {profile.height*100:F1} cm    Span {profile.span*100:F1} cm");
                }
                menu.Refresh(!options.fbt && !capturing ? "FBT off. Head and hands only." : avatar ? message : "Waiting for a VRIK avatar", status);
            }
            catch (Exception error)
            {
                capturing = false;
                HidePoints();
                message = "Calibration error. Check the log.";
                if (Time.unscaledTime > logAfter) { Debug.LogWarning(Tag + error); logAfter = Time.unscaledTime + 10; }
            }
        }

        readonly GameObject[] points = new GameObject[34];
        readonly Material[] colors = new Material[2];
        void DrawPoints()
        {
            var b = avatar.references;
            for (int i = 0; i < 17; i++)
            {
                Transform joint = i < 5 ? driver.Joint(i) : i == 5 ? b.leftUpperArm : i == 6 ? b.rightUpperArm :
                    i == 7 ? b.pelvis : i == 8 ? b.leftFoot : b.rightFoot;
                if (i==10) joint=b.head;
                if (i==11) joint=b.spine;
                if (i==12) joint=body.Upper ? body.Upper : b.chest;
                if (i==13 || i==14) joint=i==13?b.leftFoot:b.rightFoot;
                if (i>=15) joint=i==15?b.leftHand:b.rightHand;
                bool live=i==10 || i>=15 || valid[i];
                var source=i==15?leftGrip:i==16?rightGrip:head.transform;
                Point(i*2,live && (i==10 || i>=15 ? capturing : positioned[i]),
                    i>=15 ? GripPoint(i-15) : i==10 ? source.position : origin.TransformPoint(raw[i].position));
                Point(i*2+1,capturing ? (live || i<4 || i==7 || i==8 || i==9) : i!=10 && i<Roles.Length && live && joint,
                    capturing?Reference(i):joint?joint.position:Vector3.zero);
            }
        }

        void Point(int i, bool show, Vector3 position)
        {
            if (!show) { if (points[i]) points[i].SetActive(false); return; }
            int k = i % 2;
            if (!points[i])
            {
                if (!colors[k])
                {
                    var shader = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Unlit/Color");
                    if (!shader) return;
                    colors[k] = new Material(shader) { color = k == 0 ? new Color(0,.52f,.60f) : new Color(.83f,.32f,.015f), renderQueue = 4000 + k };
                    colors[k].SetInt("_ZTest", 8);
                    colors[k].SetInt("_ZWrite", 0);
                }
                var dot = points[i] = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                dot.name = k == 0 ? "FBT sensor" : "FBT joint";
                dot.transform.SetParent(transform, false);
                dot.layer = MirrorLayer;
                dot.transform.localScale = Vector3.one * (k == 0 ? .047f : .028f);
                var collider = dot.GetComponent<Collider>();
                collider.enabled = false;
                Destroy(collider);
                var renderer = dot.GetComponent<Renderer>();
                renderer.sharedMaterial = colors[k];
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            points[i].transform.position = position;
            points[i].SetActive(true);
        }

        void HidePoints() { foreach (var dot in points) if (dot && dot.activeSelf) dot.SetActive(false); }
        void DestroyPoints() { foreach (var color in colors) if (color) Destroy(color); }
    }
}
