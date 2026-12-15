using UnityEngine;
using Photon.Pun;

namespace Car2
{
    [RequireComponent(typeof(PhotonView))]
    public class Car2SteeringWheel : MonoBehaviourPunCallbacks, IPunObservable
    {
        [Header("Lenkrad Einstellungen")]
        [Tooltip("Maximale Drehung in Grad nach links und rechts (z. B. 180°).")]
        public float maxSteerAngle = 180f;

        [Tooltip("Geschwindigkeit, mit der das Lenkrad in die Ausgangsposition zurückkehrt.")]
        [SerializeField] private float returnSpeed = 5f;

        [Tooltip("Soll sich das Lenkrad automatisch zentrieren, wenn es nicht gegriffen wird?")]
        [SerializeField] private bool autoCenter = true;

        [Header("Sensor & Interaktion")]
        [SerializeField] private Transform handGrabPoint;

        [HideInInspector] public float currentSteerAngle = 0f;

        private bool isGrabbed = false;
        public bool IsGrabbed => isGrabbed;

        private Transform grabbingHand;
        private Vector3 initialHandDirection;
        private Quaternion initialWheelRotation;
        private float networkSteerAngle = 0f;

        private void Start()
        {
            initialWheelRotation = transform.localRotation;
        }

        private void Update()
        {
            bool isOwner = !PhotonNetwork.InRoom || photonView.IsMine;

            if (isGrabbed && grabbingHand != null)
            {
                CalculateSteeringAngle();
            }
            else if (autoCenter && isOwner)
            {
                currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, 0f, Time.deltaTime * returnSpeed * 100f);
                ApplyRotationToMesh(currentSteerAngle);
            }
            else if (!isOwner)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, networkSteerAngle, Time.deltaTime * 15f);
                ApplyRotationToMesh(currentSteerAngle);
            }
        }

        public void OnGrab(Transform handTransform)
        {
            if (handTransform == null) return;

            grabbingHand = handTransform;
            isGrabbed = true;

            if (PhotonNetwork.InRoom && !photonView.IsMine)
            {
                photonView.RequestOwnership();
            }

            initialHandDirection = HandDirection(handTransform);
        }

        public void OnRelease()
        {
            isGrabbed = false;
            grabbingHand = null;
        }

        private Vector3 HandDirection(Transform hand)
        {
            Quaternion rest = transform.parent != null
                ? transform.parent.rotation * initialWheelRotation
                : initialWheelRotation;
            return Quaternion.Inverse(rest) * (hand.position - transform.position);
        }

        private void CalculateSteeringAngle()
        {
            Vector3 handVector = HandDirection(grabbingHand);

            float angleDifference = Vector2.SignedAngle(
                new Vector2(initialHandDirection.x, initialHandDirection.y),
                new Vector2(handVector.x, handVector.y)
            );

            currentSteerAngle = Mathf.Clamp(currentSteerAngle - angleDifference, -maxSteerAngle, maxSteerAngle);
            initialHandDirection = handVector;

            ApplyRotationToMesh(currentSteerAngle);
        }

        private void ApplyRotationToMesh(float angle)
        {
            transform.localRotation = initialWheelRotation * Quaternion.Euler(0f, 0f, -angle);
        }

        #region Photon PUN 2 Synchronisation

        public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
        {
            if (stream.IsWriting)
            {
                stream.SendNext(currentSteerAngle);
            }
            else
            {
                networkSteerAngle = (float)stream.ReceiveNext();
            }
        }

        #endregion
    }
}