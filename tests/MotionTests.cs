using System;
using System.Linq;
using UnityEngine;
using RootMotion.FinalIK;
using Rycia.ExtendedTracking;

// Synthetic rig with known hip offset and segment lengths in metres.
// Run with -executeMethod MotionTests.Run in the Unity test project.
public static class MotionTests
{
    static Transform Bone(Transform parent,float x,float y,float z)
    {
        var bone=new GameObject("Test joint").transform;
        bone.SetParent(parent,false);
        bone.localPosition=new Vector3(x,y,z);
        return bone;
    }

    static void Check(bool valid,string message)
    {
        if (!valid) throw new Exception(message);
    }

    public static void Run()
    {
        var r=new VRIK.References {root=new GameObject("Motion tests").transform};
        var mesh=new Mesh();
        try
        {
            var offset=Quaternion.Euler(5,-9,4);
            r.pelvis=Bone(r.root,0,.9f,0);
            r.spine=Bone(r.pelvis,0,.15f,0);
            r.head=Bone(r.spine,0,.5f,0);
            r.leftUpperArm=Bone(r.spine,-.17f,.3f,0);
            r.rightUpperArm=Bone(r.spine,.17f,.3f,0);
            r.leftThigh=Bone(r.pelvis,-.1f,0,0);
            r.leftCalf=Bone(r.leftThigh,0,-.42f,0);
            r.leftFoot=Bone(r.leftCalf,0,-.40f,0);
            r.rightThigh=Bone(r.pelvis,.1f,0,0);
            r.rightCalf=Bone(r.rightThigh,0,-.42f,0);
            r.rightFoot=Bone(r.rightCalf,0,-.40f,0);
            var skin=r.root.gameObject.AddComponent<SkinnedMeshRenderer>();
            r.leftToes=Bone(r.leftFoot,0,.0835f,0);
            r.rightToes=Bone(r.rightFoot,0,.0835f,0);
            var joints=new[]{r.head,r.pelvis,r.leftThigh,r.leftCalf,r.leftFoot,r.rightThigh,r.rightCalf,r.rightFoot};
            mesh.bindposes=joints.Select(j=>j.worldToLocalMatrix).ToArray();
            skin.bones=joints;
            skin.sharedMesh=mesh;
            r.leftThigh.localPosition=Quaternion.Inverse(offset)*r.leftThigh.localPosition;
            r.rightThigh.localPosition=Quaternion.Inverse(offset)*r.rightThigh.localPosition;
            Sweep(r,new Body(r,null),offset);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(r.root.gameObject);
            UnityEngine.Object.DestroyImmediate(mesh);
        }
    }

    static void Sweep(VRIK.References r,Body body,Quaternion offset)
    {
        // A rolled belt at rest should recover its lateral alignment in a
        // recline. Keep a real side lean, and preserve flexion on the way up.
        for(int yaw=-180;yaw<180;yaw+=15)
        {
            var flat=Quaternion.Euler(0,yaw,0);
            var recline=flat*Quaternion.Euler(-90,0,0);
            var chest=flat*Quaternion.Euler(-58,0,0);
            var belt=recline*Quaternion.Euler(0,0,32);
            Check(Quaternion.Angle(Body.Reclined(belt,chest),recline)<.1f,"reclined belt roll");
            var standing=flat*Quaternion.Euler(0,0,24);
            Check(Quaternion.Angle(Body.Reclined(standing,flat),standing)<.1f,"standing roll");
            var sidePose=flat*Quaternion.Euler(0,0,90);
            Check(Quaternion.Angle(Body.Reclined(sidePose,sidePose),sidePose)<.1f,"side roll");
            foreach(int side in new[]{0,1})
            for(int lift=0;lift<=130;lift++)
            {
                var hips=Body.Reclined(belt,chest);
                body.Snapshot();
                body.AlignPelvis(hips*offset);
                var thigh=side==0 ? r.leftThigh : r.rightThigh;
                var rotation=hips*Quaternion.Euler(-lift,0,0);
                var sensor=thigh.position+rotation*Vector3.down*.42f;
                var foot=sensor+hips*Vector3.down*.4f;
                body.Leg(side,foot,hips,hips,sensor,rotation,.85f,0,1f/90,hips);
                Check(Quaternion.Angle(r.pelvis.rotation,recline*offset)<.1f,"pelvis rolled on knee lift");
                body.Restore();
            }
        }

        int count=0;
        foreach(var mode in new[]{"back","side","inverted","nap","sitting","dance","saber","cross","rollover","weight"}){
            float avg=0,max=0,hipError=0,minDot=1,maxStep=0,ankleError=0,headError=0;int samples=0;
            foreach(int hz in new[]{72,90,120,144})foreach(int side in new[]{0,1}){
                var thigh=side==0?r.leftThigh:r.rightThigh;var knee=side==0?r.leftCalf:r.rightCalf;var ankle=side==0?r.leftFoot:r.rightFoot;
                var last=Quaternion.identity;var sign=side==0?-1:1;
                for(int i=0;i<4*hz;i++){
                    float t=i*1f/hz, phase=t*Mathf.PI, a=Mathf.Sin(phase), b=Mathf.Cos(phase), fast=Mathf.Sin(phase*2);
                    float pitch=0,yaw=23,roll=0,reach=.68f,raise=0,tilt=0,across=0;
                    switch(mode){
                    case "weight":roll=sign*12*a;across=-sign*.15f*a;reach=.745f+.047f*a;break;
                    case "back":pitch=-90+12*a;tilt=sign*40*a;reach=.54f+.12f*b;break;
                    case "side":roll=sign*90+15*b;raise=20*a;tilt=sign*30;break;
                    case "inverted":pitch=180+15*a;roll=14*b;tilt=sign*25*b;break;
                    case "nap":roll=90+3*a;pitch=-32+2*b;reach=.48f;raise=50;tilt=sign*32;break;
                    case "sitting":pitch=15*b;raise=45+15*a;reach=.54f;tilt=sign*25*a;break;
                    case "dance":yaw=90*t;pitch=20*fast;roll=20*a;reach=.69f+.09f*sign*a;tilt=sign*32*fast;across=.28f*b;break;
                    case "saber":pitch=12*fast;roll=28*b;yaw=55*a;reach=.705f+.08f*fast;tilt=sign*22*a;raise=10+15*b;break;
                    case "cross":across=-sign*(.45f+.38f*b);tilt=-sign*50*a;reach=.58f;break;
                    case "rollover":pitch=-90*t;roll=15*b;tilt=sign*26*a;break;
                    }
                    var pelvis=Quaternion.Euler(pitch,yaw,roll);
                    var hip=r.pelvis.position+pelvis*(Vector3.right*(sign*.1f));
                    var axis=(Quaternion.Euler(-raise,0,0)*Vector3.down+Vector3.right*across).normalized;
                    var pole=Quaternion.AngleAxis(tilt,axis)*Quaternion.FromToRotation(Vector3.down,axis)*Vector3.forward;
                    float along=(reach*reach+.42f*.42f-.4f*.4f)/(2*reach);
                    var foot=hip+pelvis*axis*reach;
                    var expected=hip+pelvis*(axis*along+pole*Mathf.Sqrt(.42f*.42f-along*along));
                    r.pelvis.rotation=pelvis*offset*Quaternion.Euler(12*a,3,-9*b);
                    r.spine.rotation=pelvis;
                    var head=r.head.position;
                    var toes=side==0?r.leftToes:r.rightToes;
                    var rest=Quaternion.Euler(30,0,0);
                    var incoming=rest*Quaternion.Euler(22*a,0,0);
                    toes.localRotation=incoming;
                    body.Snapshot();count++;
                    body.AlignPelvis(pelvis*offset);
                    if(i%59==0) {thigh.rotation=Quaternion.AngleAxis(179,Vector3.up);knee.rotation=thigh.rotation;}
                    var shin=Quaternion.FromToRotation(pelvis*Vector3.down,foot-expected)*pelvis;
                    body.Leg(side,foot,pelvis,pelvis,expected,pelvis,.85f,0,1f/hz,shin);
                    var tracked=mode=="weight" ? Quaternion.identity : pelvis*Quaternion.Euler(70*a,90*b,15*fast);
                    body.TrackedFoot(side,tracked,rest);
                    Check(Quaternion.Angle(ankle.rotation,tracked)<.1f,"foot rotation");
                    Check(Quaternion.Angle(toes.rotation,tracked*rest)<.1f,"toe bend");
                    if(i>hz/2){
                        float error=Vector3.Distance(knee.position,expected)*1000;
                        avg+=error; samples++;max=Math.Max(max,error);
                        hipError=Math.Max(hipError,Quaternion.Angle(r.pelvis.rotation,pelvis*offset));
                        minDot=Math.Min(minDot,Vector3.Dot(thigh.rotation*Vector3.right,knee.rotation*Vector3.right));
                        minDot=Math.Min(minDot,Vector3.Dot(thigh.rotation*Vector3.right,pelvis*Vector3.Cross(pole,axis)));
                        ankleError=Math.Max(ankleError,Vector3.Distance(ankle.position,foot)*1000);
                        headError=Math.Max(headError,Vector3.Distance(head,r.head.position)*1000);
                        maxStep=Math.Max(maxStep,Quaternion.Angle(last,knee.rotation));
                    }
                    last=knee.rotation;body.Restore();
                    Check(Quaternion.Angle(toes.localRotation,incoming)<.1f,"toe restore");
                }
            }
            Debug.Log($"{mode}: knee avg/max {avg/samples:F1}/{max:F1}mm, pelvis {hipError:F2}deg, min hinge {minDot:F2}, step {maxStep:F1}deg, ankle/head {ankleError:F3}/{headError:F3}mm");
            Check(minDot>.92f && hipError<.1f && maxStep<10 && ankleError<.01f && headError<.01f && max<20,"pose");
        }
        Debug.Log($"Motion sweep passed {count} frames");
    }
}
