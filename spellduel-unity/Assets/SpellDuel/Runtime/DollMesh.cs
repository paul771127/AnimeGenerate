using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    // A single vertex-painted mesh per moving part. +Z is the front, +Y is up.
    internal sealed class DollMesh
    {
        readonly List<Vector3> v = new List<Vector3>();
        readonly List<Color> colors = new List<Color>();
        readonly List<int> tris = new List<int>();
        static readonly Dictionary<string, Mesh> models = new Dictionary<string, Mesh>();
        static Material enamel;
        internal static Vector3 V(float x,float y,float z) => new Vector3(x,y,z);
        internal static Color C(int rgb) => new Color(((rgb>>16)&255)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f);
        internal static readonly Color Cream=C(0xffefd2), Gold=C(0xffbd48), Ink=C(0x322035), Hide=C(0x6a3840);
        internal static Transform Node(Transform parent,string name,Vector3 pos)
        {
            var t=new GameObject(name).transform;
            t.SetParent(parent,false);t.localPosition=pos;
            return t;
        }
        internal static GameObject Part(Transform parent,string key,Action<DollMesh> draw)
        {
            if(!models.TryGetValue(key,out var mesh) || !mesh)
            {
                var b=new DollMesh();draw(b);
                mesh=new Mesh { name=key, vertices=b.v.ToArray(), colors=b.colors.ToArray(), triangles=b.tris.ToArray() };
                mesh.RecalculateNormals();mesh.RecalculateBounds();
                models[key]=mesh;
            }
            if(!enamel) enamel=new Material(Shader.Find("SpellDuel/Enamel") ?? Shader.Find("Sprites/Default")) {name="Doll enamel"};
            var go=Node(parent,key,Vector3.zero).gameObject;
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial=enamel;
            return go;
        }
        // Keep the fringe but tuck all sections above the hat band under its shell.
        internal void FitHat()
        {
            for(int i=0;i<v.Count;i++)
            {
                var p=v[i];float r=Mathf.Sqrt(p.x*p.x+p.z*p.z);
                float roof=.527f-Mathf.Max(0,p.y-.245f)*.93f;
                float factor=Mathf.Lerp(1,Mathf.Min(1,roof/Mathf.Max(.001f,r)),Mathf.Clamp01((p.y-.113f)/.088f));
                v[i]=V(p.x*factor,Mathf.Min(.596f,p.y),p.z*factor);
            }
        }
        void Tri(int a,int b,int c){tris.Add(a);tris.Add(b);tris.Add(c);}
        // Consecutive rings can collapse to a single vertex at the poles.
        void Join(int a,int b,int n)
        {
            for(int i=0;i<n;i++)
            {
                int j=(i+1)%n;
                if(b-a>1) Tri(a+i,a+j,b+(v.Count-b>1?i:0));
                if(v.Count-b>1) Tri(b+i,a+(b-a>1?j:0),b+j);
            }
        }
        // The cross-section uses the normal plane of a quadratic Bezier spine.
        internal void Sweep(Vector3 a,Vector3 bend,Vector3 end,float r0,float rm,float r1,Color c,
            float flat=1,int steps=6,int sides=9)
        {
            var axis=(end-a).normalized;
            var side=Vector3.Cross(axis,Mathf.Abs(axis.z)<.90f?Vector3.forward:Vector3.up).normalized;
            int prev=-1;
            for(int j=0;j<=steps;j++)
            {
                float t=(float)j/steps,s=1-t;
                var mid=s*s*a+2*t*s*bend+t*t*end;
                var tangent=(s*(bend-a)+t*(end-bend)).normalized;
                var front=Vector3.Cross(tangent,side).normalized;
                var right=Vector3.Cross(front,tangent);
                float r=s*s*r0+2*t*s*rm+t*t*r1;
                int start=v.Count;
                for(int i=0;i<(r<.00001f?1:sides);i++)
                {
                    float u=2*Mathf.PI*i/sides;
                    v.Add(mid+r*(Mathf.Cos(u)*right+flat*Mathf.Sin(u)*front));colors.Add(c);
                }
                if(prev>=0)Join(prev,start,sides);
                prev=start;
            }
        }
        internal void Rod(Vector3 a,Vector3 b,float r,Color c,int n=9) =>
            Sweep(a,(a+b)*.5f,b,r,r,r,c,1,1,n);
        internal void Oval(Vector3 pos,Vector3 radii,Color c,int n=12,float roll=0,float yaw=0)
        {
            var q=Quaternion.Euler(0,yaw,roll);
            int prev=-1,h=n/2;
            for(int j=0;j<=h;j++)
            {
                float t=Mathf.PI*(j/(float)h-.5f),r=Mathf.Cos(t);
                int start=v.Count;
                for(int i=0;i<(j==0||j==h?1:n);i++)
                {
                    float u=2*Mathf.PI*i/n;
                    v.Add(pos+q*V(Mathf.Sin(u)*r*radii.x,Mathf.Sin(t)*radii.y,Mathf.Cos(u)*r*radii.z));
                    colors.Add(c);
                }
                if(prev>=0)Join(prev,start,n);
                prev=start;
            }
        }
        // Turn a profile of (y,radius) pairs about the local Y axis.
        internal void Turn(Vector3 pos,float depth,Color c,int n,params float[] yr)
        {
            int prev=-1;
            for(int j=0;j<yr.Length;j+=2)
            {
                int start=v.Count;float r=yr[j+1];
                for(int i=0;i<(r==0?1:n);i++)
                {
                    float u=2*Mathf.PI*i/n;
                    v.Add(pos+V(r*Mathf.Sin(u),yr[j],depth*r*Mathf.Cos(u)));colors.Add(c);
                }
                if(prev>=0)Join(prev,start,n);
                prev=start;
            }
        }
        internal void Ring(Vector3 pos,float r,float width,Color color,bool vertical=false,int n=18)
        {
            Vector3 last=pos+Vector3.right*r;
            for(int i=1;i<=n;i++)
            {
                float t=2*Mathf.PI*i/n;
                var p=pos+r*(Mathf.Cos(t)*Vector3.right+Mathf.Sin(t)*(vertical?Vector3.forward:Vector3.up));
                Rod(last,p,width,color,6);last=p;
            }
        }
        internal void Jewel(Vector3 p,float r,Color color)
        {
            Oval(p,V(r,r,.48f*r),Gold,8,45);
            Oval(p+V(0,0,.33f*r),V(.72f*r,.75f*r,.38f*r),color,8,45);
            Oval(p+V(-.2f,.26f,.67f)*r,V(.17f,.16f,.06f)*r,Color.white,8);
        }
    }
}
