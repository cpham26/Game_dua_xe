using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.Vehicle
{
    /// <summary>
    /// Deployable Roadster wing. The airfoil, endplates, folding lift arms,
    /// pivots and telescopic actuators are native meshes, animated together.
    /// Appearance/animation only: the established tire/downforce tuning is retained.
    /// </summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(210)]
    public sealed class RoadsterActiveAero : MonoBehaviour
    {
        public enum WingMode { Automatic, Retracted, Deployed }
        public const string RootName = "Roadster_Active_Aero";
        private Transform wing;
        private RoadsterColorCustomizer appearance;
        private readonly List<Mesh> meshes = new List<Mesh>(12);
        private readonly Transform[] links = new Transform[8];
        private readonly Transform[] barrels = new Transform[2];
        private readonly Transform[] rods = new Transform[2];
        private readonly Transform[] joints = new Transform[4];
        private readonly List<Renderer> paintRenderers = new List<Renderer>(4);
        private readonly List<Renderer> carbonRenderers = new List<Renderer>(8);
        private float deployment;
        private float brakeAngle;
        private float target;
        private bool ready;
        private WingMode mode;

        private RoadsterIslandDrive driveController;
        public WingMode Mode => mode;
        public bool IsDeployed => deployment > .995f;
        public bool IsRetracted => deployment < .005f;
        public float Deployment => deployment;
        public float AirbrakeFactor => Mathf.Clamp01(brakeAngle / 20f) * deployment;

        public static RoadsterActiveAero Ensure(Transform root)
        {
            if (root == null) return null;
            var value = root.GetComponent<RoadsterActiveAero>();
            if (value == null) value = root.gameObject.AddComponent<RoadsterActiveAero>();
            value.Initialize(root);
            return value;
        }

        public void Initialize(Transform root)
        {
            appearance = root.GetComponent<RoadsterColorCustomizer>();
            driveController = root.GetComponent<RoadsterIslandDrive>();
            Transform shell = root.Find("TeslaRoadster_3D_Mesh");
            bool active = appearance != null && appearance.CurrentCarModelIndex == 1 && shell != null;
            if (!active)
            {
                Transform existingInShell = shell != null ? shell.Find(RootName) : null;
                if (existingInShell != null) existingInShell.gameObject.SetActive(false);
                Transform existingOnRoot = transform.Find(RootName);
                if (existingOnRoot != null) existingOnRoot.gameObject.SetActive(false);
                if (wing != null && wing.parent != null) wing.parent.gameObject.SetActive(false);
                return;
            }
            if (!ready || wing == null) Build(shell);
            wing.parent.gameObject.SetActive(true);
            RefreshMaterials(shell);
            ApplyPose();
        }

        public void SetMode(WingMode value)
        {
            mode = value;
            target = value == WingMode.Deployed ? 1f : 0f;
        }

        public void TickMechanism(float dt, float speedKmh, bool braking, bool flight)
        {
            if (!ready || appearance == null || appearance.CurrentCarModelIndex != 1) return;
            if (mode == WingMode.Automatic)
            {
                if (speedKmh > 115f || flight || braking && speedKmh > 60f) target = 1f;
                else if (speedKmh < 75f && !flight) target = 0f;
            }
            deployment = Mathf.MoveTowards(deployment, target, Mathf.Max(0f,dt) / 1.10f);
            brakeAngle = Mathf.MoveTowards(brakeAngle, braking && speedKmh > 70f ? 20f : 0f, Mathf.Max(0f,dt)*45f);
            ApplyPose();
        }

        private void LateUpdate()
        {
            // When RoadsterIslandDrive is actively driving, it ticks aero directly with live speed & braking.
            if (driveController != null && driveController.isActiveAndEnabled && !driveController.IsShowcaseParked) return;
            if (Time.timeScale > 0f) TickMechanism(Time.unscaledDeltaTime, 0f, false, false);
        }

        private Transform NewRoot(string label, Transform parent)
        {
            var child = new GameObject(label).transform;
            child.SetParent(parent,false);
            return child;
        }

        private void Build(Transform shell)
        {
            var root = NewRoot(RootName,shell);
            wing = NewRoot("Wing_Airfoil_And_Endplates",root);
            var top = new Surface();
            var bottom = new Surface();
            const int across=64, chord=12;
            for (int i=0;i<across;i++)
            for (int j=0;j<chord;j++)
            {
                float u0=i/(float)across,u1=(i+1f)/across,v0=j/(float)chord,v1=(j+1f)/chord;
                top.Quad(WingPoint(u0,v0,true),WingPoint(u1,v0,true),WingPoint(u1,v1,true),WingPoint(u0,v1,true),Vector3.up);
                bottom.Quad(WingPoint(u0,v0,false),WingPoint(u0,v1,false),WingPoint(u1,v1,false),WingPoint(u1,v0,false),Vector3.down);
            }
            for (int i=0;i<across;i++)
            {
                float u0=i/(float)across,u1=(i+1f)/across;
                top.Quad(WingPoint(u0,0,true),WingPoint(u0,0,false),WingPoint(u1,0,false),WingPoint(u1,0,true),Vector3.forward);
                top.Quad(WingPoint(u0,1,true),WingPoint(u1,1,true),WingPoint(u1,1,false),WingPoint(u0,1,false),Vector3.back);
            }
            for (int side=-1;side<=1;side+=2)
            {
                // Tapered endplate: raised wing reveals the full painted tip;
                // retraction nests it along the black upper tail corner.
                float x=side*.957f;
                Vector3[] outline = { new Vector3(x,.040f,.151f),new Vector3(x,.025f,-.162f),
                    new Vector3(x,-.192f,-.135f),new Vector3(x,-.113f,.128f) };
                top.Prism(outline,new Vector3(side*.012f,0f,0f));
            }
            AddSurface(top,wing,"Wing_Paint",true);
            AddSurface(bottom,wing,"Wing_Carbon_Underside",false);
            var unitBox=new Surface(); unitBox.Box(Vector3.zero,Vector3.one);
            Mesh beamMesh=Own(unitBox.Mesh("Aero_Link_Shared"));
            var cylinder=new Surface(); cylinder.Cylinder(.5f,1f,20);
            Mesh roundMesh=Own(cylinder.Mesh("Aero_Pivot_Shared"));
            for(int i=0;i<4;i++)
            {
                links[i*2]=AddShared(beamMesh,root,"Wing_Lower_Lift_Arm_"+i,false);
                links[i*2+1]=AddShared(beamMesh,root,"Wing_Upper_Lift_Arm_"+i,false);
                joints[i]=AddShared(roundMesh,root,"Wing_Hinge_Pin_"+i,false);
            }
            for(int i=0;i<2;i++)
            {
                barrels[i]=AddShared(roundMesh,root,"Wing_Actuator_Barrel_"+i,false);
                rods[i]=AddShared(roundMesh,root,"Wing_Actuator_Rod_"+i,false);
            }
            ready=true;
            ApplyPose();
        }

        private static Vector3 WingPoint(float u,float v,bool top)
        {
            float x=(u*2f-1f)*.949f;
            float sweep=.025f*(1f-(u*2f-1f)*(u*2f-1f));
            float z=Mathf.Lerp(.152f,-.155f,v)+sweep;
            float camber=.019f*Mathf.Sin(v*Mathf.PI);
            float thickness=.007f+.016f*Mathf.Sin(v*Mathf.PI);
            return new Vector3(x,camber+(top?thickness*.5f:-thickness*.5f),z);
        }

        private void ApplyPose()
        {
            if(wing==null)return;
            float t=deployment*deployment*(3f-2f*deployment);
            wing.localPosition=new Vector3(0f,.847f+t*.350f,-2.020f-t*.045f);
            wing.localRotation=Quaternion.Euler(-6f+12f*t+brakeAngle*t,0f,0f);
            for(int i=0;i<4;i++)
            {
                float side=i<2?-1f:1f;
                float dz=(i%2==0)?.071f:-.065f;
                Vector3 bottom=new Vector3(side*.582f,.803f,-2.00f+dz);
                Vector3 upper=wing.localPosition+wing.localRotation*new Vector3(side*.582f,-.016f,dz);
                // Two equal rigid arms fold outward inside the deck tray. The
                // actuator extends; the support arms retain their real length.
                const float armLength=.208f;
                Vector3 span=upper-bottom;
                Vector3 fold=Vector3.right*side;
                float reach=Mathf.Sqrt(Mathf.Max(0f,armLength*armLength-span.sqrMagnitude*.25f));
                Vector3 elbow=(bottom+upper)*.5f+fold*reach;
                PoseBeam(links[i*2],bottom,elbow,new Vector2(.022f,.027f));
                PoseBeam(links[i*2+1],elbow,upper,new Vector2(.022f,.027f));
                joints[i].localPosition=elbow;
                joints[i].localRotation=Quaternion.Euler(0f,0f,90f);
                joints[i].localScale=new Vector3(.042f,.038f,.042f);
            }
            for(int i=0;i<2;i++)
            {
                float side=i==0?-1f:1f;
                Vector3 a=new Vector3(side*.540f,.803f,-1.905f);
                Vector3 b=wing.localPosition+wing.localRotation*new Vector3(side*.560f,-.018f,-.065f);
                PoseBeam(barrels[i],a,Vector3.Lerp(a,b,.61f),new Vector2(.027f,.027f));
                PoseBeam(rods[i],Vector3.Lerp(a,b,.49f),b,new Vector2(.014f,.014f));
            }
        }

        private static void PoseBeam(Transform item,Vector3 a,Vector3 b,Vector2 thickness)
        {
            Vector3 d=b-a;
            item.localPosition=(a+b)*.5f;
            item.localRotation=d.sqrMagnitude>.000001f?Quaternion.FromToRotation(Vector3.up,d):Quaternion.identity;
            item.localScale=new Vector3(thickness.x,Mathf.Max(.001f,d.magnitude),thickness.y);
        }

        private Transform AddShared(Mesh mesh,Transform parent,string label,bool paint,bool castShadows=false)
        {
            var child=NewRoot(label,parent);
            child.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=child.gameObject.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode=castShadows?ShadowCastingMode.On:ShadowCastingMode.Off;
            (paint?paintRenderers:carbonRenderers).Add(renderer);
            return child;
        }
        private Mesh Own(Mesh mesh){meshes.Add(mesh);return mesh;}
        private void AddSurface(Surface surface,Transform parent,string label,bool paint)=>AddShared(Own(surface.Mesh(label)),parent,label,paint,castShadows:true);
        private void RefreshMaterials(Transform shell)
        {
            Renderer body=shell.Find("TeslaRoadster_Body")?.GetComponent<Renderer>();
            Renderer carbon=shell.Find("TeslaRoadster_Carbon")?.GetComponent<Renderer>();
            foreach(var r in paintRenderers)if(r!=null)r.sharedMaterial=body!=null?body.sharedMaterial:null;
            foreach(var r in carbonRenderers)if(r!=null)r.sharedMaterial=carbon!=null?carbon.sharedMaterial:null;
        }
        private void OnDestroy(){foreach(var m in meshes)if(m!=null)RoadsterQuickSetup.SafeDestroy(m);}

        private sealed class Surface
        {
            readonly List<Vector3> v=new List<Vector3>(),n=new List<Vector3>();
            readonly List<Vector2> uv=new List<Vector2>();
            readonly List<int> t=new List<int>();
            public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal)
            {
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),normal)<0f){Vector3 q=b;b=d;d=q;}
                int i=v.Count;
                Vector3 face=Vector3.Cross(b-a,c-a).normalized;
                if(face.sqrMagnitude<.5f)face=Vector3.Cross(c-a,d-a).normalized;
                if(face.sqrMagnitude<.5f)return;
                v.AddRange(new[]{a,b,c,d});n.AddRange(new[]{face,face,face,face});
                uv.AddRange(new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up});
                if(Vector3.Cross(b-a,c-a).sqrMagnitude>1e-14f)t.AddRange(new[]{i,i+1,i+2});
                if(Vector3.Cross(c-a,d-a).sqrMagnitude>1e-14f)t.AddRange(new[]{i,i+2,i+3});
            }
            public void Prism(Vector3[] points,Vector3 thickness)
            {
                Vector3 outward=thickness.normalized;
                for(int i=1;i+1<points.Length;i++)
                {
                    Quad(points[0],points[i],points[i+1],points[0],-outward);
                    Quad(points[0]+thickness,points[i]+thickness,points[i+1]+thickness,points[0]+thickness,outward);
                }
                for(int i=0;i<points.Length;i++){int j=(i+1)%points.Length;Quad(points[i],points[j],points[j]+thickness,points[i]+thickness,Vector3.Cross(points[j]-points[i],thickness));}
            }
            public void Box(Vector3 c,Vector3 s)
            {
                Vector3 h=s*.5f;
                var p=new[]{c+new Vector3(-h.x,-h.y,-h.z),c+new Vector3(h.x,-h.y,-h.z),c+new Vector3(h.x,h.y,-h.z),c+new Vector3(-h.x,h.y,-h.z),
                    c+new Vector3(-h.x,-h.y,h.z),c+new Vector3(h.x,-h.y,h.z),c+new Vector3(h.x,h.y,h.z),c+new Vector3(-h.x,h.y,h.z)};
                Quad(p[0],p[1],p[2],p[3],Vector3.back);Quad(p[4],p[5],p[6],p[7],Vector3.forward);
                Quad(p[0],p[4],p[7],p[3],Vector3.left);Quad(p[1],p[5],p[6],p[2],Vector3.right);
                Quad(p[3],p[2],p[6],p[7],Vector3.up);Quad(p[0],p[1],p[5],p[4],Vector3.down);
            }
            public void Cylinder(float radius,float height,int sides)
            {
                for(int i=0;i<sides;i++)
                {
                    float a=i*Mathf.PI*2f/sides,b=(i+1)*Mathf.PI*2f/sides;
                    Vector3 x=new Vector3(Mathf.Cos(a)*radius,0f,Mathf.Sin(a)*radius),y=new Vector3(Mathf.Cos(b)*radius,0f,Mathf.Sin(b)*radius);
                    Quad(x+Vector3.down*height*.5f,y+Vector3.down*height*.5f,y+Vector3.up*height*.5f,x+Vector3.up*height*.5f,(x+y).normalized);
                }
            }
            public Mesh Mesh(string label)
            {
                var m=new Mesh{name=label};m.SetVertices(v);m.SetNormals(n);m.SetUVs(0,uv);m.SetTriangles(t,0);m.RecalculateBounds();m.RecalculateTangents();return m;
            }
        }
    }
}
