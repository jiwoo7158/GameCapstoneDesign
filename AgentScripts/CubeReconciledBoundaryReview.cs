// One-off Editor investigation; outside Assets, never compiled into the game.
var summaries = new System.Collections.Generic.List<object>();
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
var edgeMethod = typeof(FragmentDataTests).GetMethod("BuildGeometricEdgeCounts", flags);
var sliceMethod = typeof(MeshSlicer).GetMethod("SliceCageWithResult", flags);
var capMethod = typeof(MeshSlicer).GetMethod("TriangulateDeferredCutFaces", flags);
var cube = UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);
cube.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
try
{
    foreach (float simplificationRatio in new[] { .0025f, 0f })
    foreach (int planeCount in new[] { 2, 12 })
    {
        var planes = new System.Collections.Generic.List<UnityEngine.Plane>();
        if (planeCount == 2)
        {
            planes.Add(new UnityEngine.Plane(new UnityEngine.Vector3(.37f,.21f,.905f).normalized, UnityEngine.Vector3.zero));
            planes.Add(new UnityEngine.Plane(new UnityEngine.Vector3(-.4226442f,-.6542734f,-.62713486f).normalized,
                new UnityEngine.Vector3(.0173578225f,.0268707369f,.02575617f)));
        }
        else
        {
            for(int i=0;i<10;i++)
            {
                float a=i*UnityEngine.Mathf.PI*2f/10f;
                var n=new UnityEngine.Vector3(UnityEngine.Mathf.Cos(a),0,UnityEngine.Mathf.Sin(a));
                planes.Add(new UnityEngine.Plane(n,n*.35f));
            }
            planes.Add(new UnityEngine.Plane(UnityEngine.Vector3.up,UnityEngine.Vector3.up*.35f));
            planes.Add(new UnityEngine.Plane(UnityEngine.Vector3.down,UnityEngine.Vector3.down*.35f));
        }
        var current=new FragmentData(cube.GetComponent<UnityEngine.MeshFilter>().sharedMesh);
        var parts=new System.Collections.Generic.List<FragmentData>();
        int failures=0, recovered=0;
        for(int i=0;i<planes.Count;i++)
        {
            var p=planes[i];
            object[] args={current,p.normal,p.ClosestPointOnPlane(UnityEngine.Vector3.zero),
                UnityEngine.Vector2.one,UnityEngine.Vector2.zero,900,i,null,null,true,simplificationRatio};
            var r=(MeshSliceResult)sliceMethod.Invoke(null,args);
            parts.Add(r.TopSlice);current=r.BottomSlice;
            failures+=r.Diagnostics.FailureCount;recovered+=r.Diagnostics.RecoveredLoopCount;
        }
        var finalCaps=(CutBoundaryDiagnostics)capMethod.Invoke(null,new object[]{current,UnityEngine.Vector2.one,UnityEngine.Vector2.zero});
        var body=GeometryReconciler.ReconcileBody(parts,current);
        var bodyMesh=body.ToMesh();var insideMesh=current.ToMesh();
        try
        {
            object[] edgeArgs={bodyMesh,.00001f,null,null};
            var counts=(System.Collections.Generic.Dictionary<(int,int),int>)edgeMethod.Invoke(null,edgeArgs);
            var positions=(System.Collections.Generic.List<UnityEngine.Vector3>)edgeArgs[2];
            var map=(int[])edgeArgs[3];
            var owners=new System.Collections.Generic.Dictionary<(int,int),(int submesh,int a,int b)>();
            for(int sm=0;sm<bodyMesh.subMeshCount;sm++)
            {
                int[] t=bodyMesh.GetTriangles(sm);
                for(int i=0;i<t.Length;i+=3)
                {
                    if(map[t[i]]==map[t[i+1]] || map[t[i+1]]==map[t[i+2]] || map[t[i+2]]==map[t[i]])continue;
                    for(int j=0;j<3;j++)
                    {
                        int a=map[t[i+j]],b=map[t[i+(j+1)%3]];
                        var key=a<b?(a,b):(b,a);
                        if(counts[key]==1)owners[key]=(sm,a,b);
                    }
                }
            }
            var examples=new System.Collections.Generic.List<object>();
            int open=0,capOpen=0,oppositeCovered=0,anyCovered=0;
            foreach(var kv in owners)
            {
                open++;var o=kv.Value;if(o.submesh==body.CutFaceSubMeshIndex)capOpen++;
                var a=positions[o.a];var b=positions[o.b];var ab=b-a;float length=ab.magnitude;
                var any=new System.Collections.Generic.List<(float,float)>();
                var opposite=new System.Collections.Generic.List<(float,float)>();
                var overlaps=new System.Collections.Generic.List<object>();
                foreach(var other in owners)
                {
                    if(other.Key==kv.Key)continue;
                    var x=positions[other.Value.a];var y=positions[other.Value.b];
                    if(UnityEngine.Vector3.Cross(ab,x-a).magnitude/length>.00001f ||
                       UnityEngine.Vector3.Cross(ab,y-a).magnitude/length>.00001f)continue;
                    float tx=UnityEngine.Vector3.Dot(x-a,ab)/ab.sqrMagnitude;
                    float ty=UnityEngine.Vector3.Dot(y-a,ab)/ab.sqrMagnitude;
                    float low=UnityEngine.Mathf.Max(0,UnityEngine.Mathf.Min(tx,ty));
                    float high=UnityEngine.Mathf.Min(1,UnityEngine.Mathf.Max(tx,ty));
                    if(high-low<=.00001f/length)continue;
                    any.Add((low,high));
                    if(UnityEngine.Vector3.Dot(ab,y-x)<0)opposite.Add((low,high));
                    overlaps.Add(new {start=x.ToString("R"),end=y.ToString("R"),sm=other.Value.submesh});
                }
                bool covered=Covered(any,.00001f/length),opposed=Covered(opposite,.00001f/length);
                if(covered)anyCovered++;if(opposed)oppositeCovered++;
                if(examples.Count<8 || !opposed)examples.Add(new {start=a.ToString("R"),end=b.ToString("R"),sm=o.submesh,
                    originalParts=FindParts(a,b),covered,opposed,overlaps});
            }
            object[] insideArgs={insideMesh,.00001f,null,null};
            var ic=(System.Collections.Generic.Dictionary<(int,int),int>)edgeMethod.Invoke(null,insideArgs);
            int insideOpen=0;foreach(var count in ic.Values)if(count==1)insideOpen++;
            int originalCopied=0;foreach(var part in parts)originalCopied+=part.Triangles[0].Count/3;
            var gapProbe = new UnityEngine.Vector3(
                (-.224031344f + 1.31015483E-08f - .217719659f)/3f, -.5f,
                (.2952196f + .368011773f + .2957902f)/3f);
            int gapProbeCoveringTriangles=0;
            double bottomFaceArea=0;
            int[] original=bodyMesh.GetTriangles(0);var bodyPositions=bodyMesh.vertices;
            for(int i=0;i<original.Length;i+=3)
            {
                var a=bodyPositions[original[i]];var b=bodyPositions[original[i+1]];var c=bodyPositions[original[i+2]];
                if(UnityEngine.Mathf.Abs(a.y+.5f)>1e-6f||UnityEngine.Mathf.Abs(b.y+.5f)>1e-6f||UnityEngine.Mathf.Abs(c.y+.5f)>1e-6f)continue;
                bottomFaceArea+=UnityEngine.Vector3.Cross(b-a,c-a).magnitude*.5;
                double area=CrossXZ(b-a,c-a);
                if(System.Math.Abs(area)<1e-12)continue;
                double u=CrossXZ(b-a,gapProbe-a),v=CrossXZ(c-b,gapProbe-b),w=CrossXZ(a-c,gapProbe-c);
                if((u>=-1e-10&&v>=-1e-10&&w>=-1e-10)||(u<=1e-10&&v<=1e-10&&w<=1e-10))gapProbeCoveringTriangles++;
            }
            // Reconciliation should only copy original triangles and mirror final caps.
            summaries.Add(new {planeCount,simplificationRatio,bodyVertices=bodyMesh.vertexCount,bodyTriangles=bodyMesh.triangles.Length/3,
                originalTrianglesBeforeReconcile=originalCopied,originalTrianglesAfter=bodyMesh.GetTriangles(0).Length/3,
                interiorCapTriangles=insideMesh.GetTriangles(1).Length/3,bodyCapTriangles=bodyMesh.GetTriangles(1).Length/3,
                insideOpen,open,capOpen,anyCovered,oppositeCovered,failures,recovered,
                triangulationFailed=finalCaps.TriangulationFailureCount,bottomFaceArea,gapProbeCoveringTriangles,examples});

            string FindParts(UnityEngine.Vector3 a,UnityEngine.Vector3 b)
            {
                var found=new System.Collections.Generic.List<int>();
                for(int pi=0;pi<parts.Count;pi++)
                {
                    var part=parts[pi];var tris=part.Triangles[0];bool matched=false;
                    for(int i=0;i<tris.Count && !matched;i+=3)for(int j=0;j<3;j++)
                    {
                        var x=part.Vertices[tris[i+j]].position;var y=part.Vertices[tris[i+(j+1)%3]].position;
                        if(((a-x).sqrMagnitude<1e-10f&&(b-y).sqrMagnitude<1e-10f)||
                           ((a-y).sqrMagnitude<1e-10f&&(b-x).sqrMagnitude<1e-10f)) {matched=true;break;}
                    }
                    if(matched)found.Add(pi);
                }
                return string.Join(",",found);
            }
        }
        finally {UnityEngine.Object.DestroyImmediate(bodyMesh);UnityEngine.Object.DestroyImmediate(insideMesh);}
    }
    return summaries;
}
finally {UnityEngine.Object.DestroyImmediate(cube);}

bool Covered(System.Collections.Generic.List<(float,float)> intervals,float tolerance)
{
    intervals.Sort((a,b)=>a.Item1.CompareTo(b.Item1));float end=0;
    foreach(var interval in intervals)
    {
        if(interval.Item1>end+tolerance)return false;
        end=UnityEngine.Mathf.Max(end,interval.Item2);
    }
    return end>=1-tolerance;
}

double CrossXZ(UnityEngine.Vector3 a,UnityEngine.Vector3 b) {return (double)a.x*b.z-(double)a.z*b.x;}
