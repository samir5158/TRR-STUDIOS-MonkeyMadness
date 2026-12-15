using Car2;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.InputSystem;

// Auf das Auto-Root legen (zusammen mit Rigidbody und PhotonView).
[RequireComponent(typeof(Rigidbody), typeof(PhotonView))]
public class TRRCar : MonoBehaviourPunCallbacks
{
    [Header("Raeder")]
    public WheelCollider frontLeft, frontRight, rearLeft, rearRight;

    [Header("Fahren & Handling")]
    public float motorTorque = 1000f;       // Bei schwerem Auto (2000 kg) auf 1500-2000 erhoehen
    public float brakeTorque = 3000f;
    public float maxSteerAngle = 35f;
    public float steerSpeed = 8f;           // Wie schnell die Raeder einlenken
    public float turnAssist = 1.5f;         // Hilft beim Drehen in Kurven
    public float gripAssist = 3f;           // Weniger Wegrutschen zur Seite
    public float maxSpeed = 16f;            // m/s
    public Vector3 centerOfMass = new Vector3(0f, -0.4f, 0f);

    [Header("Sitz")]
    public Transform eyePoint;   // Kopfposition des Fahrers, blaue Achse = vorne
    public Transform exitPoint;  // neben der Tuer, auf Kopfhoehe
    public float enterDistance = 2f;

    [Header("Optional")]
    public Car2SteeringWheel steeringWheel;
    public Transform[] wheelVisuals = new Transform[4]; // VL, VR, HL, HR (Drehpunkt in der Radmitte!)
    public AudioSource engineSound;                     // mit Loop-Clip

    [Header("Gorilla-Rig")]
    public Transform playerRoot;          // oberstes Objekt des Rigs
    public Transform playerHead;          // Main Camera
    public Rigidbody playerBody;
    public Behaviour[] movementScripts;   // z.B. das Gorilla-Player-Script
    public Collider[] playerColliders;    // Koerper, Kopf, Haende

    Rigidbody body;
    InputAction enterAction, steerAction, gasAction, reverseAction;
    int driver = -1; // ActorNumber des Fahrers, -1 = frei
    bool iAmDriving;
    bool? lastKinematicState;
    float currentSteer;
    Vector3 seatOffset;
    float seatYawOffset;
    WheelCollider[] wheels;
    Quaternion[] visualOffsets = new Quaternion[4];
    Vector3 lastPosition;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        body.centerOfMass = centerOfMass;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        enterAction = new InputAction(binding: "<XRController>{RightHand}/primaryButton"); // A-Taste
        steerAction = new InputAction(binding: "<XRController>{LeftHand}/thumbstick");
        gasAction = new InputAction(binding: "<XRController>{RightHand}/trigger");
        reverseAction = new InputAction(binding: "<XRController>{LeftHand}/trigger");

        // Zum Testen am PC: E, W, S, A, D
        enterAction.AddBinding("<Keyboard>/e");
        gasAction.AddBinding("<Keyboard>/w");
        reverseAction.AddBinding("<Keyboard>/s");
        steerAction.AddCompositeBinding("2DVector")
            .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");

        wheels = new[] { frontLeft, frontRight, rearLeft, rearRight };
        for (int i = 0; i < wheels.Length && i < wheelVisuals.Length; i++)
            if (wheels[i] != null && wheelVisuals[i] != null)
                visualOffsets[i] = Quaternion.Inverse(wheels[i].transform.rotation) * wheelVisuals[i].rotation;

        lastPosition = transform.position;
    }

    public override void OnEnable()
    {
        base.OnEnable();
        enterAction?.Enable(); steerAction?.Enable(); gasAction?.Enable(); reverseAction?.Enable();
    }

    public override void OnDisable()
    {
        base.OnDisable();
        enterAction?.Disable(); steerAction?.Disable(); gasAction?.Disable(); reverseAction?.Disable();
    }

    void Update()
    {
        if (enterAction == null || !enterAction.WasPressedThisFrame()) return;

        if (iAmDriving) Exit();
        else if (driver == -1 && playerHead != null && eyePoint != null &&
                 Vector3.Distance(playerHead.position, eyePoint.position) < enterDistance)
            Enter();
    }

    void Enter()
    {
        if (playerRoot == null || playerHead == null || eyePoint == null) return;

        iAmDriving = true;
        SetPlayerStateForDriving(true);

        float turn = Mathf.DeltaAngle(playerHead.eulerAngles.y, eyePoint.eulerAngles.y);
        playerRoot.RotateAround(playerHead.position, Vector3.up, turn);
        playerRoot.position += eyePoint.position - playerHead.position;

        Quaternion seatYaw = Quaternion.Euler(0f, eyePoint.eulerAngles.y, 0f);
        seatOffset = Quaternion.Inverse(seatYaw) * (playerRoot.position - eyePoint.position);
        seatYawOffset = playerRoot.eulerAngles.y - eyePoint.eulerAngles.y;

        if (PhotonNetwork.InRoom)
        {
            if (!photonView.IsMine) photonView.RequestOwnership();
            photonView.RPC(nameof(SetDriver), RpcTarget.AllBuffered, PhotonNetwork.LocalPlayer.ActorNumber);
        }
        else driver = 0; // Test ohne Verbindung
    }

    void Exit()
    {
        iAmDriving = false;

        if (playerRoot != null && playerHead != null && exitPoint != null)
        {
            playerRoot.position += exitPoint.position - playerHead.position;
            float exitTurn = Mathf.DeltaAngle(playerHead.eulerAngles.y, exitPoint.eulerAngles.y);
            playerRoot.RotateAround(playerHead.position, Vector3.up, exitTurn);
            Physics.SyncTransforms();
        }

        SetPlayerStateForDriving(false);

        if (PhotonNetwork.InRoom) photonView.RPC(nameof(SetDriver), RpcTarget.AllBuffered, -1);
        else driver = -1;
    }

    void SetPlayerStateForDriving(bool driving)
    {
        if (movementScripts != null)
            foreach (var s in movementScripts)
            {
                if (s == null) continue;
                s.enabled = !driving;
                // Gorilla-Player: alte Handpositionen vergessen, sonst schleudert es dich weg
                if (!driving) s.SendMessage("InitializeValues", SendMessageOptions.DontRequireReceiver);
            }

        if (playerColliders != null)
            foreach (var c in playerColliders)
                if (c != null) c.enabled = !driving;

        if (playerBody != null)
        {
            if (driving) playerBody.isKinematic = true;
            else
            {
                playerBody.isKinematic = false;
                playerBody.linearVelocity = Vector3.zero;
                playerBody.angularVelocity = Vector3.zero;
            }
        }
    }

    // Raeder und Motorsound, sichtbar/hoerbar fuer alle
    void UpdateEffects()
    {
        for (int i = 0; i < wheels.Length && i < wheelVisuals.Length; i++)
        {
            if (wheels[i] == null || wheelVisuals[i] == null) continue;
            wheels[i].GetWorldPose(out Vector3 pos, out Quaternion rot);
            wheelVisuals[i].SetPositionAndRotation(pos, rot * visualOffsets[i]);
        }

        float speed = (transform.position - lastPosition).magnitude / Mathf.Max(Time.deltaTime, 0.0001f);
        lastPosition = transform.position;

        if (engineSound == null) return;
        if (driver == -1) { if (engineSound.isPlaying) engineSound.Stop(); return; }
        if (!engineSound.isPlaying) engineSound.Play();
        engineSound.pitch = Mathf.Lerp(engineSound.pitch,
            Mathf.Lerp(0.8f, 2f, Mathf.Clamp01(speed / Mathf.Max(maxSpeed, 0.01f))), Time.deltaTime * 5f);
    }

    // Spieler folgt dem Sitz (nur Drehung um Y, gegen Motion Sickness)
    void LateUpdate()
    {
        UpdateEffects();
        if (!iAmDriving || playerRoot == null || eyePoint == null) return;

        Quaternion seatYaw = Quaternion.Euler(0f, eyePoint.eulerAngles.y, 0f);
        playerRoot.SetPositionAndRotation(
            eyePoint.position + seatYaw * seatOffset,
            Quaternion.Euler(0f, eyePoint.eulerAngles.y + seatYawOffset, 0f));
    }

    bool AnyWheelGrounded()
    {
        foreach (var w in wheels) if (w != null && w.isGrounded) return true;
        return false;
    }

    void SetWheels(float torque, float brake)
    {
        foreach (var w in wheels)
        {
            if (w == null) continue;
            w.motorTorque = torque;
            w.brakeTorque = brake;
        }
    }

    void FixedUpdate()
    {
        if (body == null) return;

        // Nur der Besitzer rechnet die Physik, alle anderen bekommen die Position per Netzwerk
        bool simulate = !PhotonNetwork.InRoom || photonView.IsMine;
        if (lastKinematicState != !simulate)
        {
            body.isKinematic = !simulate;
            lastKinematicState = !simulate;
        }
        if (!simulate) return;

        float targetSteer = 0f, throttle = 0f;
        if (iAmDriving)
        {
            if (steeringWheel != null && steeringWheel.IsGrabbed && Mathf.Abs(steeringWheel.maxSteerAngle) > 0.001f)
                targetSteer = Mathf.Clamp(steeringWheel.currentSteerAngle / steeringWheel.maxSteerAngle, -1f, 1f);
            else
                targetSteer = Mathf.Clamp(steerAction.ReadValue<Vector2>().x, -1f, 1f);

            throttle = Mathf.Clamp(gasAction.ReadValue<float>() - reverseAction.ReadValue<float>(), -1f, 1f);
        }

        // Weiches Einlenken, bei hohem Tempo weniger Einschlag (stabiler)
        float forwardSpeed = Vector3.Dot(body.linearVelocity, transform.forward);
        float speedAbs = Mathf.Abs(forwardSpeed);
        currentSteer = Mathf.Lerp(currentSteer, targetSteer, Time.fixedDeltaTime * steerSpeed);
        float angle = currentSteer * maxSteerAngle * Mathf.Lerp(1f, 0.5f, speedAbs / Mathf.Max(maxSpeed, 0.01f));
        if (frontLeft != null) frontLeft.steerAngle = angle;
        if (frontRight != null) frontRight.steerAngle = angle;

        // Allrad, Anfahr-Boost, aktives Bremsen beim Richtungswechsel
        bool changingDirection = (throttle > 0.1f && forwardSpeed < -0.5f) || (throttle < -0.1f && forwardSpeed > 0.5f);
        float boost = Mathf.Lerp(1.5f, 1f, Mathf.Clamp01(speedAbs / 5f));
        float torque = (!changingDirection && body.linearVelocity.magnitude < maxSpeed) ? throttle * motorTorque * boost : 0f;

        float brake;
        if (changingDirection) brake = brakeTorque;
        else if (driver == -1) brake = brakeTorque;          // geparkt: stehen bleiben
        else if (Mathf.Abs(throttle) < 0.05f) brake = brakeTorque * 0.15f; // sanftes Ausrollen
        else brake = 0f;

        SetWheels(torque, brake);

        // Lenkhilfe und Seitenhalt, nur am Boden und mit Fahrer
        if (iAmDriving && speedAbs > 0.4f && AnyWheelGrounded())
        {
            float speedFactor = Mathf.Clamp01(speedAbs / 4f);
            Vector3 av = body.angularVelocity;
            av.y = Mathf.Lerp(av.y, currentSteer * turnAssist * Mathf.Sign(forwardSpeed) * speedFactor, Time.fixedDeltaTime * 6f);
            body.angularVelocity = av;

            Vector3 lateral = transform.right * Vector3.Dot(body.linearVelocity, transform.right);
            body.AddForce(-lateral * gripAssist, ForceMode.Acceleration);
        }
    }

    [PunRPC]
    void SetDriver(int actorNumber) => driver = actorNumber;

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        if (otherPlayer != null && otherPlayer.ActorNumber == driver) driver = -1;
    }

    public override void OnLeftRoom()
    {
        if (iAmDriving) Exit();
        driver = -1;
    }
}
