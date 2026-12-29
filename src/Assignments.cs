using System;
using System.Collections.Generic;

namespace Rycia.ExtendedTracking
{
    public sealed partial class TrackerBridge
    {
        internal static readonly string[] Sources = { "LeftElbow","RightElbow","LeftKnee","RightKnee","Chest",
            "LeftShoulder","RightShoulder","Waist","LeftFoot","RightFoot",null,"Spine","UpperChest",
            "LeftAnkle","RightAnkle","Camera","Keyboard","LeftWrist","RightWrist","LeftHand","RightHand",
            "LeftUpperArm","RightUpperArm","LeftThigh","RightThigh","Hip","Head","LeftLowerLeg","RightLowerLeg" };
        internal const string Automatic="Automatic";
        internal const string DevicePrefix="Device  ";
        internal static string[] Targets => Array.FindAll(Roles,x=>x!=null);

        internal List<string> Candidates()
        {
            steam.requested=true;
            var choices=new List<string>{Automatic};
            foreach(var name in Sources) if(name!=null) choices.Add(name);
            foreach(var serial in steam.Serials) choices.Insert(1,DevicePrefix+serial);
            return choices;
        }
        internal string Mapping(string target) => options.mapping[Array.IndexOf(Roles,target)] ?? Automatic;

        internal void Assign(string target,string source)
        {
            int i=Array.IndexOf(Roles,target);
            if(i<0 || Mapping(target)==source) return;
            Cancel();
            if(source==Automatic) source=null;
            int old=source==null?-1:Array.IndexOf(options.mapping,source);
            if(old>=0) SetSource(old,null);
            SetSource(i,source);
            message="Assignment changed. Calibrate in a T-pose.";
            Save();
        }
        void SetSource(int i,string source)
        {
            options.mapping[i]=source;
            seen[i]=false;
            deviceId[i]=0;
            if(i>=4 && i<=6) aligned[i-4]=false;
            if(i<4) driver?.SetMount(i,UnityEngine.Vector3.zero);
            foreach(var saved in data.profiles)
            {
                saved.mask &= ~(1<<i);
                if(i==13 || i==14) saved.ankleMount[i-13]=UnityEngine.Vector3.zero;
                if(i==8 || i==9) saved.physicalFoot[i-8]=default;
                if(i<4) saved.mount[i]=UnityEngine.Vector3.zero;
            }
        }

        internal int SourceIndex(int i)
        {
            var selected=options.mapping[i];
            if(string.IsNullOrEmpty(selected))
                return Array.IndexOf(options.mapping,Roles[i])>=0 ? -1 : i;
            if(selected.StartsWith(DevicePrefix,StringComparison.Ordinal)) return -2;
            return Array.IndexOf(Sources,selected);
        }
    }
}
