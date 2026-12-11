using System;
using Capstone.Fragments;
using UnityEngine;
using UnityEngine.Rendering;

// Test data only. Meshes/materials are persisted by the editor capture tool.
public sealed class FragmentTestLayout : ScriptableObject
{
    public const int CurrentVersion = 2;
    public int version = CurrentVersion;
    public string sourceScene;
    public string capturedUtc;
    public float fixedDeltaTime;
    public Vector3 gravity;
    public bool hasCamera;
    public Vector3 cameraPosition;
    public Quaternion cameraRotation;
    public bool cameraOrthographic;
    public float cameraFieldOfView, cameraOrthoSize, cameraNear, cameraFar;
    public Item[] items = Array.Empty<Item>();

    [Serializable]
    public sealed class Item
    {
        public string name;
        public Mesh mesh;
        public enum ColliderKind { Box, ConvexMesh }
        public ColliderKind colliderKind;
        public Mesh colliderMesh;
        public Mesh generatedSourceMesh;
        public MeshColliderCookingOptions cookingOptions;
        public Material[] materials;
        public Vector3 position, scale;
        public Quaternion rotation;
        public int layer;
        public ShadowCastingMode shadowCasting;
        public bool receiveShadows;
        public LightProbeUsage lightProbeUsage;
        public ReflectionProbeUsage reflectionProbeUsage;
        public uint renderingLayerMask;
        public Vector3 boxCenter, boxSize;
        public float contactOffset;
        public PhysicsMaterial physicsMaterial;
        public LayerMask bodyIncludeLayers, bodyExcludeLayers, colliderIncludeLayers, colliderExcludeLayers;
        public int layerOverridePriority;
        public Capstone.Fragments.FragmentData data;
        public bool permissionPresent, permissionAllowed;
        public bool retirementPermissionPresent, retirementPermissionAllowed;
        public float mass, linearDamping, angularDamping, sleepThreshold, maxAngularVelocity, maxLinearVelocity, maxDepenetrationVelocity;
        public bool useGravity, detectCollisions, sleeping, automaticCenterOfMass, automaticInertiaTensor;
        public Vector3 velocity, angularVelocity, centerOfMass, inertiaTensor;
        public Quaternion inertiaTensorRotation;
        public RigidbodyConstraints constraints;
        public CollisionDetectionMode collisionDetection;
        public RigidbodyInterpolation interpolation;
        public int solverIterations, solverVelocityIterations;
    }
}
