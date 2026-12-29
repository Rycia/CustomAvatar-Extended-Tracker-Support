using System;
using System.Collections.Generic;
using RootMotion.FinalIK;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rycia.ExtendedTracking
{
    // A single rigid lower-arm bone transfers wrist twist to the elbow.
    // Give its vertices a smooth rotation gradient without changing the
    // original asset, animation hierarchy, or tracked hand transform.
    internal sealed class ForearmSkin : IForearmTwist, IDisposable
    {
        const int Steps=8;
        readonly Transform[][] bands=new Transform[2][];
        readonly Transform[] hands=new Transform[2];
        readonly List<(SkinnedMeshRenderer skin,Mesh original,Mesh copy,Transform[] bones)> edits=
            new List<(SkinnedMeshRenderer,Mesh,Mesh,Transform[])>();

        readonly bool[] active=new bool[2];
        public bool Supports(int side) => active[side];

        public void Attach(VRIK.References b)
        {
            hands[0]=b.leftHand;
            hands[1]=b.rightHand;
            var arms=new[]{b.leftForearm,b.rightForearm};
            foreach(var skin in b.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!skin.sharedMesh || !skin.sharedMesh.isReadable || skin.name=="HeadChop skin") continue;
                try { Prepare(skin,arms); }
                catch(Exception ex)
                {
                    Debug.LogWarning("[ExtendedTrackers] Forearm skin unavailable on "+skin.name+": "+ex.Message);
                }
            }
            Debug.Log("[ExtendedTrackers] Forearm twist meshes="+edits.Count+" left="+Supports(0)+" right="+Supports(1));
        }

        void Prepare(SkinnedMeshRenderer skin,Transform[] arms)
        {
            var mesh=skin.sharedMesh;
            var bones=skin.bones;
            var bind=mesh.bindposes;
            if (bones.Length!=bind.Length) return;
            var index=new[]{-1,-1};
            var start=new Vector3[2];
            var direction=new Vector3[2];
            for(int s=0;s<2;s++)
            {
                var arm=arms[s];
                if (!arm || !hands[s] || hands[s].parent!=arm) continue;
                int a=Array.IndexOf(bones,arm), h=Array.IndexOf(bones,hands[s]);
                if (a<0 || h<0) continue;
                // Respect rigs that already skin a dedicated twist chain.
                if (Array.Exists(bones,x=>x && x.parent==arm && x!=hands[s] &&
                    (x.name.IndexOf("twist",StringComparison.OrdinalIgnoreCase)>=0 ||
                     x.name.IndexOf("roll",StringComparison.OrdinalIgnoreCase)>=0))) continue;
                start[s]=bind[a].inverse.MultiplyPoint3x4(Vector3.zero);
                var axis=bind[h].inverse.MultiplyPoint3x4(Vector3.zero)-start[s];
                if (axis.sqrMagnitude<1e-9f) continue;
                direction[s]=axis/axis.sqrMagnitude;
                index[s]=a;
            }
            if (index[0]<0 && index[1]<0) return;
            var vertices=mesh.vertices;
            var counts=mesh.GetBonesPerVertex();
            var weights=mesh.GetAllBoneWeights();
            if (counts.Length!=vertices.Length || weights.Length==0) return;
            var output=new List<BoneWeight1>(weights.Length);
            var sizes=new byte[vertices.Length];
            int[] first={-1,-1};
            int total=bones.Length, cursor=0;
            for(int v=0;v<vertices.Length;v++)
            {
                int n=counts[v],begin=output.Count;
                for(int j=0;j<n;j++)
                {
                    var w=weights[cursor++];
                    int s=w.boneIndex==index[0]?0:w.boneIndex==index[1]?1:-1;
                    if (s<0) { output.Add(w); continue; }
                    float distance=Vector3.Dot(vertices[v]-start[s],direction[s]);
                    float t=LimbMath.TwistFraction(distance)*Steps;
                    if (t<.001f) { output.Add(w); continue; }
                    if (first[s]<0) { first[s]=total; total+=Steps; }
                    int lo=n>=4 ? Mathf.RoundToInt(t) : (int)t;
                    float mix=n>=4 ? 0 : t-lo;
                    if (mix>.001f)
                    {
                        var next=w;
                        next.boneIndex=first[s]+lo;
                        next.weight*=mix;
                        output.Add(next);
                        w.weight*=1-mix;
                    }
                    if (lo>0) w.boneIndex=first[s]+lo-1;
                    output.Add(w);
                }
                // Unity requires descending weights per vertex.
                for(int j=begin+1;j<output.Count;j++)
                {
                    var item=output[j];
                    int k=j;
                    while(k>begin && output[k-1].weight<item.weight)
                    {
                        output[k]=output[k-1];
                        k--;
                    }
                    output[k]=item;
                }
                sizes[v]=(byte)(output.Count-begin);
            }
            if (total==bones.Length) return;
            var palette=new Transform[total];
            bones.CopyTo(palette,0);
            Array.Resize(ref bind,total);
            for(int s=0;s<2;s++)
            {
                if (first[s]<0) continue;
                if (bands[s]==null)
                {
                    bands[s]=new Transform[Steps];
                    for(int j=0;j<Steps;j++)
                    {
                        var child=new GameObject("FBT forearm "+j).transform;
                        child.SetParent(arms[s],false);
                        bands[s][j]=child;
                    }
                }
                for(int j=0;j<Steps;j++)
                {
                    palette[first[s]+j]=bands[s][j];
                    bind[first[s]+j]=bind[index[s]];
                }
            }
            var copy=Object.Instantiate(mesh);
            try
            {
                copy.bindposes=bind;
                using(var c=new NativeArray<byte>(sizes,Allocator.Temp))
                using(var w=new NativeArray<BoneWeight1>(output.ToArray(),Allocator.Temp))
                    copy.SetBoneWeights(c,w);
                skin.bones=palette;
                skin.sharedMesh=copy;
                edits.Add((skin,mesh,copy,bones));
                for(int s=0;s<2;s++) active[s]|=first[s]>=0;
            }
            catch
            {
                skin.bones=bones;
                skin.sharedMesh=mesh;
                Object.Destroy(copy);
                throw;
            }
        }

        public void Turn(int side,float degrees)
        {
            var axis=hands[side].localPosition.normalized;
            var chain=bands[side];
            for(int j=0;j<Steps;j++)
                chain[j].localRotation=Quaternion.AngleAxis(degrees*(j+1)/Steps,axis);
        }

        public void Reset()
        {
            foreach(var chain in bands)
                if (chain!=null)
                    foreach(var bone in chain)
                        if (bone) bone.localRotation=Quaternion.identity;
        }

        public void Dispose()
        {
            foreach(var edit in edits)
            {
                if (edit.skin && edit.skin.sharedMesh==edit.copy)
                {
                    edit.skin.bones=edit.bones;
                    edit.skin.sharedMesh=edit.original;
                }
                if (edit.copy) Object.Destroy(edit.copy);
            }
            edits.Clear();
            foreach(var chain in bands)
                if (chain!=null)
                    foreach(var bone in chain)
                        if (bone) Object.Destroy(bone.gameObject);
        }
    }
}
