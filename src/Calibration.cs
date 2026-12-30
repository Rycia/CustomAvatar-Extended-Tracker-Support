using System;
using UnityEngine;

namespace Rycia.ExtendedTracking
{
    [Serializable]
    public sealed class Options
    {
        public bool fbt = true, shoulders = true, emulatedElbows = true, emulatedLegs = true;
        public float shoulderStrength=25, hipShift=50;
        public int style;
        public string[] mapping=new string[15];
        public float armCm, legCm, heightCm;
        public bool adaptive = true, markers = true, enabled = true;
        public int disabled;
        public float arms = 90, legs = 85, chest = 80;
        public bool Use(int i) => fbt && (disabled & (1 << i)) == 0 && (enabled || (i >= 7 && i <= 9));
    }

    [Serializable]
    public sealed class Profile
    {
        public string avatar;
        public int mask;
        public float height, span, armFactor = 1;
        public Quaternion[] neutral = new Quaternion[15];
        public Vector3[] ankleMount = new Vector3[2];
        public Quaternion[] physicalFoot = new Quaternion[2];
        public Vector3[] shoulder = new Vector3[2];
        public Pose[] offsets = new Pose[4];
        public Vector3[] mount = new Vector3[4];
        public Quaternion[] alignment = new Quaternion[3];
    }

    public static class TrackingSpace
    {
        public static Quaternion YawDifference(Quaternion head,Quaternion source)
        {
            // Extract only the yaw of the relative orientation. Independent
            // Euler readings jump by 180 degrees at vertical head pitch.
            var q=head*Quaternion.Inverse(source);
            float length=Mathf.Sqrt(q.y*q.y+q.w*q.w);
            return length>.001f ? new Quaternion(0,q.y/length,0,q.w/length) : Quaternion.identity;
        }
    }

    public sealed class StartGate
    {
        // Each control arms independently after release. A held grip must
        // not swallow a fresh trigger press or the opposite hand's squeeze.
        int armed;
        public int Active { get; private set; }

        public bool Start(int style,int buttons,float elapsed)
        {
            if (style==0) return elapsed>=5;
            armed|=(~buttons)&15;
            Active=armed&buttons;
            return style==1 ? Active!=0 : (Active&3)!=0 && (Active&12)!=0;
        }

        public bool Start(int style,bool left,bool right,float elapsed) =>
            Start(style,(left?1:0)|(right?4:0),elapsed);
    }

    public sealed class Sample
    {
        public Pose mean;
        Pose start;
        public int count;
        public float seconds;
        public bool Ready => seconds >= .55f && count >= 12;

        public void Clear() { count = 0; seconds = 0; }

        public void Push(Pose value, float dt)
        {
            if (count == 0 || dt > .12f || Vector3.Distance(start.position, value.position) > .045f ||
                Quaternion.Angle(start.rotation, value.rotation) > 9)
            {
                start = mean = value;
                count = 1;
                seconds = 0;
                return;
            }
            seconds += dt;
            float alpha = 1f / ++count;
            mean.position = Vector3.Lerp(mean.position, value.position, alpha);
            mean.rotation = Quaternion.Slerp(mean.rotation, value.rotation, alpha);
        }

        public static float EyeHeight(float headY,float groundHeight,float leftY,float rightY)
        {
            float estimate=headY-(leftY+rightY)*.5f+.08f;
            return Mathf.Abs(leftY-rightY)<.06f && Mathf.Abs(estimate-groundHeight)<.25f ? estimate : groundHeight;
        }

        public static Pose Relative(Pose sensor, Vector3 point, Quaternion rotation)
        {
            var inv = Quaternion.Inverse(sensor.rotation);
            return new Pose(inv * (point - sensor.position), inv * rotation);
        }

        // All poses here are unscaled tracking-space samples. Custom Avatars applies
        // avatar scale and its authored bone offsets after these mount corrections.
        public static Pose BaseOffset(int i, Pose sensor, Pose head, float height)
        {
            var facing = Quaternion.LookRotation(Vector3.ProjectOnPlane(head.forward, Vector3.up));
            Vector3 floor = head.position - Vector3.up * height;
            if (i == 10) return Relative(sensor, head.position, facing);
            if (i == 7) return Relative(sensor, floor + Vector3.up * (height * 4 / 7), facing);
            float lateral = Vector3.Dot(sensor.position - floor, facing * Vector3.right);
            return Relative(sensor, floor + facing * Vector3.right * lateral,
                facing * Quaternion.Euler(0, i == 8 ? -10 : 10, 0));
        }
    }
}
