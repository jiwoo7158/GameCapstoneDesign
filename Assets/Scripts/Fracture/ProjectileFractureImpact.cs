using UnityEngine;

/// <summary>
/// Sends a projectile collision to the character destruction controller.
/// Add this component to a projectile that already has a Collider and Rigidbody.
/// </summary>
[RequireComponent(typeof(Collider))]
public sealed class ProjectileFractureImpact : MonoBehaviour
{
    //GameCapstoneDesign
    [Header("Impact Fracture Type")]
    [SerializeField]
    private ImpactFractureType fractureType = ImpactFractureType.Default;

    [SerializeField]
    [Tooltip("Local-space blade direction. Used only by the Blade fracture type.")]
    private Vector3 localBladeAxis = Vector3.right;

    [SerializeField, Min(0.001f)]
    private float impactRadius = 0.25f;

    [SerializeField, Min(0.001f)]
    private float penetrationDepth = 0.4f;

    [SerializeField, Min(0f)]
    private float minimumImpactSpeed = 0.1f;

    [SerializeField]
    private bool triggerOnlyOnce = true;

    private Rigidbody projectileRigidbody;
    private Vector3 previousVelocity;
    private bool impactHandled;

    private void Awake()
    {
        projectileRigidbody = GetComponent<Rigidbody>();
        previousVelocity = projectileRigidbody != null
            ? projectileRigidbody.linearVelocity
            : Vector3.zero;
    }

    private void FixedUpdate()
    {
        if (projectileRigidbody != null)
        {
            previousVelocity = projectileRigidbody.linearVelocity;
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if ((triggerOnlyOnce && impactHandled) || collision.contactCount == 0)
        {
            return;
        }

        CharacterDestructionController target =
            collision.collider.GetComponentInParent<CharacterDestructionController>();
        if (target == null)
        {
            return;
        }

        ContactPoint contact = collision.GetContact(0);
        Vector3 travelDirection = GetTravelDirection(collision, contact.normal);
        float impactSpeed = GetImpactSpeed(collision);
        if (impactSpeed < minimumImpactSpeed)
        {
            return;
        }

        impactHandled = target.TryApplyLocalFractureImpact(
            contact.point,
            contact.normal,
            travelDirection,
            impactRadius,
            penetrationDepth,
            GetImpactStrength(collision, impactSpeed),
            impactSpeed,
            projectileRigidbody != null ? projectileRigidbody.mass : 1f,
            fractureType,
            GetFractureAxis());
    }

    //GameCapstoneDesign
    private Vector3 GetFractureAxis()
    {
        if (fractureType != ImpactFractureType.Blade ||
            localBladeAxis.sqrMagnitude <= Mathf.Epsilon)
        {
            return Vector3.zero;
        }

        return transform.TransformDirection(localBladeAxis.normalized);
    }

    private Vector3 GetTravelDirection(Collision collision, Vector3 surfaceNormal)
    {
        if (previousVelocity.sqrMagnitude > Mathf.Epsilon)
        {
            return previousVelocity.normalized;
        }

        if (collision.relativeVelocity.sqrMagnitude > Mathf.Epsilon)
        {
            return collision.relativeVelocity.normalized;
        }

        return -surfaceNormal.normalized;
    }

    private float GetImpactSpeed(Collision collision)
    {
        if (previousVelocity.sqrMagnitude > Mathf.Epsilon)
        {
            return previousVelocity.magnitude;
        }

        return collision.relativeVelocity.magnitude;
    }

    private float GetImpactStrength(Collision collision, float impactSpeed)
    {
        float rigidbodyMass = projectileRigidbody != null
            ? projectileRigidbody.mass
            : 1f;
        return Mathf.Max(collision.impulse.magnitude, impactSpeed * rigidbodyMass);
    }
}
