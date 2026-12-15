using Photon.Pun;
using UnityEngine;

// Aufs Auto-Hauptobjekt legen (dort wo Rigidbody und TRRCar sind).
// Haelt das Auto am Boden: Abtrieb, Kipp-Schutz, Anti-Roll, Rueckstellung.
[RequireComponent(typeof(Rigidbody))]
public class CarStabilizer : MonoBehaviour
{
    [Header("Abtrieb (drueckt das Auto auf den Boden)")]
    public float downforce = 2f;             // zusaetzlich pro m/s Tempo, wirkt wie Beschleunigung
    public float constantDownforce = 5f;     // immer, auch im Stand (m/s²)

    [Header("Kipp-Schutz")]
    [Tooltip("Haelt das Auto waagerecht. Hoeher = kippt schwerer.")]
    public float uprightStrength = 4f;
    [Tooltip("Dämpft Wippen vorne/hinten und seitlich.")]
    public float rollPitchDamping = 3f;
    [Tooltip("Maximale Neigung in Grad, bis zu der es frei kippen darf")]
    public float freeTiltAngle = 12f;

    [Header("Anti-Roll (Achsen gleichen sich aus)")]
    public WheelCollider frontLeft, frontRight, rearLeft, rearRight;
    public float antiRollForce = 6000f;

    [Header("Schwerpunkt")]
    [Tooltip("Setzt den Schwerpunkt automatisch mittig zwischen die 4 Raeder (gegen Hochgehen hinten/vorne)")]
    public bool autoCenterOfMass = true;
    [Tooltip("Wie weit unter der Radmitte (Meter)")]
    public float centerOfMassDrop = 0.15f;

    [Header("Notfall")]
    [Tooltip("Fahrer ruettelt nicht, aber falls das Auto auf dem Dach liegt: nach X Sekunden aufrichten. 0 = aus")]
    public float flipResetTime = 3f;

    Rigidbody body;
    PhotonView view;
    float flippedTimer;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        view = GetComponent<PhotonView>();
    }

    void Start()
    {
        if (!autoCenterOfMass) return;
        if (frontLeft == null || frontRight == null || rearLeft == null || rearRight == null) return;

        Vector3 mid = (frontLeft.transform.position + frontRight.transform.position
                     + rearLeft.transform.position + rearRight.transform.position) / 4f;
        body.centerOfMass = transform.InverseTransformPoint(mid) + Vector3.down * centerOfMassDrop;
    }

    void FixedUpdate()
    {
        // Nur der Besitzer rechnet die Physik
        if (PhotonNetwork.InRoom && view != null && !view.IsMine) return;
        if (body.isKinematic) return;

        bool grounded = AnyGrounded();
        float speed = body.linearVelocity.magnitude;

        // 1. Abtrieb
        body.AddForce(Vector3.down * (constantDownforce + speed * downforce), ForceMode.Acceleration);

        // 2. Anti-Roll pro Achse
        if (grounded)
        {
            AntiRoll(frontLeft, frontRight);
            AntiRoll(rearLeft, rearRight);
        }

        // 3. Auto bleibt waagerecht (Gieren um die Hochachse bleibt frei!)
        Vector3 up = transform.up;
        float tilt = Vector3.Angle(up, Vector3.up);
        if (tilt > freeTiltAngle && tilt < 100f)
        {
            Vector3 axis = Vector3.Cross(up, Vector3.up);
            float strength = (tilt - freeTiltAngle) / 90f;
            body.AddTorque(axis * strength * uprightStrength, ForceMode.Acceleration);
        }

        // 4. Wippen daempfen (nur Roll/Pitch, nicht Lenken)
        Vector3 localAV = transform.InverseTransformDirection(body.angularVelocity);
        localAV.x *= 1f - Mathf.Clamp01(rollPitchDamping * Time.fixedDeltaTime);
        localAV.z *= 1f - Mathf.Clamp01(rollPitchDamping * Time.fixedDeltaTime);
        body.angularVelocity = transform.TransformDirection(localAV);

        // 5. Umgekippt? Nach einer Weile aufrichten
        if (flipResetTime > 0f && tilt > 100f && speed < 1.5f)
        {
            flippedTimer += Time.fixedDeltaTime;
            if (flippedTimer >= flipResetTime) Unflip();
        }
        else flippedTimer = 0f;
    }

    void AntiRoll(WheelCollider left, WheelCollider right)
    {
        if (left == null || right == null) return;
        // Ohne Federweg kann nichts berechnet werden (vorher: Division durch 0 = NaN)
        if (left.suspensionDistance < 0.001f || right.suspensionDistance < 0.001f) return;

        float travelL = 1f, travelR = 1f;
        bool groundedL = left.GetGroundHit(out WheelHit hitL);
        bool groundedR = right.GetGroundHit(out WheelHit hitR);
        if (groundedL) travelL = Mathf.Clamp01((-left.transform.InverseTransformPoint(hitL.point).y - left.radius) / left.suspensionDistance);
        if (groundedR) travelR = Mathf.Clamp01((-right.transform.InverseTransformPoint(hitR.point).y - right.radius) / right.suspensionDistance);

        float force = (travelL - travelR) * antiRollForce;
        if (float.IsNaN(force) || float.IsInfinity(force)) return;

        if (groundedL) body.AddForceAtPosition(left.transform.up * -force, left.transform.position);
        if (groundedR) body.AddForceAtPosition(right.transform.up * force, right.transform.position);
    }

    bool AnyGrounded()
    {
        return (frontLeft != null && frontLeft.isGrounded) || (frontRight != null && frontRight.isGrounded)
            || (rearLeft != null && rearLeft.isGrounded) || (rearRight != null && rearRight.isGrounded);
    }

    void Unflip()
    {
        flippedTimer = 0f;
        float yaw = transform.eulerAngles.y;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.position += Vector3.up * 1.5f;
        body.rotation = Quaternion.Euler(0f, yaw, 0f);
    }
}
