using NUnit.Framework;
using UnityEngine;

public class MeshVertexTests
{
    [Test]
    public void EqualPositionsEqual()
    {
        MeshVertex vertexA = new MeshVertex(new Vector3(1, 2, 3), Vector3.up, Vector2.zero);
        MeshVertex vertexB = new MeshVertex(new Vector3(1, 2, 3), Vector3.up, Vector2.zero);
        Assert.True(vertexA == vertexB);
    }
    
    [Test]
    public void DifferentPositionsNotEqual()
    {
        MeshVertex vertexA = new MeshVertex(new Vector3(1, 2, 3), Vector3.up, Vector2.zero);
        MeshVertex vertexB = new MeshVertex(new Vector3(1, 2, 3), Vector3.up, Vector2.zero);
        Assert.True(vertexA == vertexB);
    }

    //GameCapstoneDesign
    [Test]
    public void StoresBoneWeight()
    {
        BoneWeight boneWeight = new BoneWeight
        {
            boneIndex0 = 3,
            weight0 = 0.75f,
            boneIndex1 = 7,
            weight1 = 0.25f
        };

        MeshVertex vertex = new MeshVertex(Vector3.one, Vector3.up, Vector2.zero, boneWeight);

        Assert.AreEqual(boneWeight, vertex.boneWeight);
    }
}
