using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

//GameCapstoneDesign
public sealed class SelectiveFragmentSeparatorTests
{
    [Test]
    public void Select_WeakImpactKeepsEveryFragmentAttached()
    {
        List<FragmentData> fragments = CreateCandidates();
        var options = new FragmentSeparationOptions
        {
            enabled = true,
            minimumImpactStrength = 1f,
            fullSeparationImpactStrength = 5f
        };

        FragmentSeparationResult result = SelectiveFragmentSeparator.Select(
            fragments,
            Vector3.zero,
            0.5f,
            options);

        Assert.That(result.DetachedFragments, Is.Empty);
        Assert.That(result.AttachedFragments, Has.Count.EqualTo(3));
    }

    [Test]
    public void Select_MediumImpactDetachesOnlySomeFragments()
    {
        List<FragmentData> fragments = CreateCandidates();
        var options = new FragmentSeparationOptions
        {
            enabled = true,
            minimumImpactStrength = 1f,
            fullSeparationImpactStrength = 5f,
            externalSurfaceWeight = 1f,
            bodyConnectionPenalty = 1f
        };

        FragmentSeparationResult result = SelectiveFragmentSeparator.Select(
            fragments,
            Vector3.zero,
            2f,
            options);

        Assert.That(result.DetachedFragments.Count, Is.GreaterThan(0));
        Assert.That(result.DetachedFragments.Count, Is.LessThan(fragments.Count));
        Assert.That(result.AttachedFragments.Count, Is.GreaterThan(0));
    }

    [Test]
    public void Select_StrongImpactDetachesEveryEligibleFragment()
    {
        List<FragmentData> fragments = CreateCandidates();
        var options = new FragmentSeparationOptions
        {
            enabled = true,
            minimumImpactStrength = 1f,
            fullSeparationImpactStrength = 5f
        };

        FragmentSeparationResult result = SelectiveFragmentSeparator.Select(
            fragments,
            Vector3.zero,
            5f,
            options);

        Assert.That(result.DetachedFragments, Has.Count.EqualTo(3));
        Assert.That(result.AttachedFragments, Is.Empty);
    }

    private static List<FragmentData> CreateCandidates()
    {
        return new List<FragmentData>
        {
            CreateTriangleFragment(new Vector3(0f, 0f, 0f), true, false),
            CreateTriangleFragment(new Vector3(1f, 0f, 0f), false, false),
            CreateTriangleFragment(new Vector3(2f, 0f, 0f), true, true)
        };
    }

    private static FragmentData CreateTriangleFragment(
        Vector3 offset,
        bool hasExternalSurface,
        bool touchesBody)
    {
        var fragment = new FragmentData(3, 6);
        var weight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
        fragment.Vertices.Add(new MeshVertex(offset + Vector3.zero, Vector3.forward, Vector2.zero, default, weight));
        fragment.Vertices.Add(new MeshVertex(offset + Vector3.right, Vector3.forward, Vector2.right, default, weight));
        fragment.Vertices.Add(new MeshVertex(offset + Vector3.up, Vector3.forward, Vector2.up, default, weight));

        TriangleProvenance surface = hasExternalSurface
            ? TriangleProvenance.Original(0)
            : TriangleProvenance.UnknownCut();
        fragment.AddTriangle(0, 1, 2, SlicedMeshSubmesh.Default, surface);

        if (touchesBody)
        {
            fragment.AddTriangle(
                0,
                2,
                1,
                SlicedMeshSubmesh.CutFace,
                TriangleProvenance.Cut(1, 0, 0, 0, FragmentSliceSide.Bottom));
        }

        fragment.CalculateBounds();
        return fragment;
    }
}
