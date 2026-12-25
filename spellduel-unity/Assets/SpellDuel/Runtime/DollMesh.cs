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
            // Keep the curved outline dense; trim hidden facets on thread, studs and piping.
            float radius=Mathf.Max(r0,Mathf.Max(rm,r1));
            if(radius<.021f) { sides=6; if(steps>1)steps=Mathf.Max(3,steps-2); }
            else if(radius<.051f) sides=8;
            else sides=Mathf.Max(sides,radius>.09f?12:9);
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
            // Spend segments on silhouettes; leave tiny inlays inexpensive.
            float size=Mathf.Max(radii.x,Mathf.Max(radii.y,radii.z));
            if(size<.034f)n=8;
            else if(size<.069f)n=10;
            else if(size<.113f)n=Mathf.Min(n,14);
            else n=Mathf.Max(n,size>.32f?28:size>.172f?18:14);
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
                    colors.Add(size>.075f ? Color.Lerp(c,Ink,.15f*Mathf.Clamp01(.24f-Mathf.Sin(t))) : c);
                }
                if(prev>=0)Join(prev,start,n);
                prev=start;
            }
        }
        // Turn a profile of (y,radius) pairs about the local Y axis.
        internal void Turn(Vector3 pos,float depth,Color c,int n,params float[] yr)
        {
            n=Mathf.Max(n,n>=16?24:16);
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
        // Deformations are local to a single primitive and baked once into the cached mesh.
        internal int Mark => v.Count;
        // Opaque mesh alpha selects the skin, hair, or ink lighting ramp.
        internal void Ramp(int start,float key)
        {
            for(int i=start;i<colors.Count;i++){
                var c=colors[i]; c.a=key; colors[i]=c;
            }
        }
        // A continuous convex eyelid patch, curved to the forehead and cheek.
        internal void Lid(int side,float w,float h,float lift,float depth,Color c)
        {
            const int n=26;
            int center=v.Count;
            Vector3 Eye(float x,float y) {
                float u=.184f+x;
                return V(side*u,y+lift+.119f*x,.423f-.965f*u*u+.004f*y+depth);
            }
            v.Add(Eye(0,0));colors.Add(c);
            for(int j=0;j<n;j++) {
                float a=j*2*Mathf.PI/n;
                float x=Mathf.Cos(a);
                float y=Mathf.Sin(a);
                v.Add(Eye(w*x,h*y*(y>0?.91f:1.03f)*(1-.22f*x*x)));
                colors.Add(c);
                int one=center+1+j,two=center+1+(j+1)%n;
                if(side>0)Tri(center,one,two);else Tri(center,two,one);
            }
        }
        internal void Sculpt(int start,Func<Vector3,Vector3> warp)
        {
            for(int i=start;i<v.Count;i++)v[i]=warp(v[i]);
        }
        internal void Tint(int start,Func<Vector3,Color,Color> paint)
        {
            for(int i=start;i<v.Count;i++)colors[i]=paint(v[i],colors[i]);
        }
        internal static float Wash(float x,float width)
        {
            float u=x/width;
            return Mathf.Exp(-u*u);
        }
        // Brush a curved lock along a spine. The convex front carries a warm
        // reflected band and a tapered ribbon of light without a texture.
        internal void Lock(Vector3 a,Vector3 m,Vector3 tip,float radius,Color c,float phase)
        {
            int prev=-1;
            const int n=12;
            var glow=Color.Lerp(c,C(0xffc47b),.58f);
            for(int j=0;j<=10;j++)
            {
                float t=j/10f,u=1-t;
                var p=u*u*a+2*u*t*m+t*t*tip;
                var dir=(u*(m-a)+t*(tip-m)).normalized;
                var side=Vector3.Cross(dir,Vector3.forward).normalized;
                var front=Vector3.Cross(side,dir);
                float r=radius*(.47f*u+3.19f*t*u*u+.79f*t*u);
                int start=v.Count;
                for(int i=0;i<(j<10?n:1);i++)
                {
                    float q=2*Mathf.PI*i/n,x=Mathf.Cos(q),z=-Mathf.Sin(q);
                    float lobe=.50f+.11f*Mathf.Cos(4*x+phase);
                    v.Add(p+r*(x*side+z*lobe*front));
                    float streak=Wash(t-.439f-.081f*x-.045f*phase,.064f);
                    float shine=(.021f+.18f*streak)*Mathf.Max(0,z)*(.72f+.28f*Mathf.Cos(8*x+phase));
                    var baseTint=Color.Lerp(c,Ink,.12f*x*x+.14f*t*t);
                    colors.Add(Color.Lerp(baseTint,glow,shine));
                }
                if(prev>=0)Join(prev,start,n);
                prev=start;
            }
        }
        // One continuous two-sided bat wing. The web dips between the fingers.
        internal void Wing(int sign,Color bone,Color skin)
        {
            const int spans=27,rows=9;
            int first=v.Count;
            for(int j=0;j<=rows;j++)
            {
                float t=j/(float)rows;
                for(int i=0;i<=spans;i++)
                {
                    float u=i/(float)spans;
                    float dip=Mathf.Sin(3*Mathf.PI*u);
                    float x=.046f+.614f*u;
                    float y=.092f+.29f*Mathf.Sin(2.48f*u)+.04f*u;
                    float lower=-.142f-.193f*Mathf.Sin(Mathf.PI*u)+.408f*u*u+.112f*Mathf.Abs(dip);
                    var p=V(sign*(x-.13f*t*u*(1-u)),Mathf.Lerp(y,lower,t),
                        -.149f*u+.059f*dip*dip*Mathf.Sin(t*Mathf.PI));
                    float thickness=.012f+.031f*Wash(t,.165f)+.012f*Wash(dip,.25f);
                    var ink=Color.Lerp(skin,bone,Mathf.Clamp01(.08f+.96f*Wash(t,.139f)+.62f*Wash(dip,.31f)+.32f*t));
                    v.Add(p+Vector3.forward*thickness);colors.Add(ink);
                    v.Add(p-Vector3.forward*thickness);colors.Add(ink);
                }
            }
            int step=2*(spans+1);
            void Quad(int a,int b,int c,int d)
            {
                if(sign>0){Tri(a,b,c);Tri(a,c,d);}
                else {Tri(a,c,b);Tri(a,d,c);}
            }
            for(int j=0;j<rows;j++)for(int i=0;i<spans;i++)
            {
                int a=first+j*step+2*i,b=a+2,c=b+step,d=a+step;
                Quad(a,d,c,b);Quad(a+1,b+1,c+1,d+1);
                if(j==0)Quad(a,b,b+1,a+1);
                if(j==rows-1)Quad(d,d+1,c+1,c);
                if(i==0)Quad(a,a+1,d+1,d);
                if(i==spans-1)Quad(b,c,c+1,b+1);
            }
            Sweep(V(.405f*sign,.365f,-.089f),V(.429f*sign,.475f,-.099f),V(.501f*sign,.487f,-.117f),.041f,.042f,0,Cream);
        }
        internal void Jewel(Vector3 p,float r,Color color)
        {
            Oval(p-V(0,.06f*r,.06f*r),V(1.04f*r,1.04f*r,.49f*r),C(0x98401f),12);
            Oval(p,V(r,r,.48f*r),Gold,12,45);
            Oval(p+V(0,0,.33f*r),V(.72f*r,.75f*r,.38f*r),color,8,45);
            Oval(p+V(-.2f,.26f,.67f)*r,V(.17f,.16f,.06f)*r,Color.white,8);
        }
    }
}
