using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Data structure containing geometry and skinning data for a single vertex
/// </summary>
public struct MeshVertex
{
    public Vector3 position;
    //GameCapstoneDesign: Temporary current-pose coordinate used only for
    // cage classification and edge/plane intersection. The source position
    // remains the coordinate written to the skinned output mesh.
    public Vector3 slicePosition;
    public Vector3 normal;
    public Vector2 uv;
    //GameCapstoneDesign
    public Vector4 tangent;
    //GameCapstoneDesign
    public BoneWeight boneWeight;
    internal CutBoundaryPoint boundaryPoint;
    internal CutVertexSource boundarySource;

    public MeshVertex(Vector3 position)
    {
        this.position = position;
        this.slicePosition = position;
        this.normal = Vector3.zero;
        this.uv = Vector2.zero;
        //GameCapstoneDesign
        this.tangent = default;
        //GameCapstoneDesign
        this.boneWeight = default;
        this.boundaryPoint = null;
        this.boundarySource = CutVertexSource.FromVertex(position);
    }

    public MeshVertex(Vector3 position, Vector3 normal, Vector2 uv)
    {
        this.position = position;
        this.slicePosition = position;
        this.normal = normal;
        this.uv = uv;
        //GameCapstoneDesign
        this.tangent = default;
        //GameCapstoneDesign
        this.boneWeight = default;
        this.boundaryPoint = null;
        this.boundarySource = CutVertexSource.FromVertex(position);
    }

    //GameCapstoneDesign
    public MeshVertex(Vector3 position, Vector3 normal, Vector2 uv, BoneWeight boneWeight)
        : this(position, normal, uv, default, boneWeight)
    {
    }

    //GameCapstoneDesign
    public MeshVertex(Vector3 position, Vector3 normal, Vector2 uv, Vector4 tangent, BoneWeight boneWeight)
        : this(position, position, normal, uv, tangent, boneWeight)
    {
    }

    //GameCapstoneDesign
    public MeshVertex(
        Vector3 position,
        Vector3 slicePosition,
        Vector3 normal,
        Vector2 uv,
        Vector4 tangent,
        BoneWeight boneWeight)
    {
        this.position = position;
        this.slicePosition = slicePosition;
        this.normal = normal;
        this.uv = uv;
        this.tangent = tangent;
        this.boneWeight = boneWeight;
        this.boundaryPoint = null;
        this.boundarySource = CutVertexSource.FromVertex(position);
    }

    public override bool Equals(object obj)
    {
        if (!(obj is MeshVertex)) return false;
       
        return ((MeshVertex)obj).position.Equals(this.position);
    }

    public static bool operator ==(MeshVertex lhs, MeshVertex rhs)
    {
        return lhs.Equals(rhs);
    }

    public static bool operator !=(MeshVertex lhs, MeshVertex rhs)
    {
        return !lhs.Equals(rhs);
    }

    public override int GetHashCode()
    {
        return this.position.GetHashCode();
    }

    [ExcludeFromCoverage]
    public override string ToString()
    {
        //GameCapstoneDesign
        return $"Position = {position}, Normal = {normal}, UV = {uv}, Tangent = {tangent}, BoneWeight = {boneWeight}";
    }
}
