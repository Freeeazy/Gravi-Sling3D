using UnityEngine;

namespace GraviSling.Structures
{
    /// <summary>
    /// Sandbox-only free-fly camera for testing structures in the StructureGenerator scene.
    /// Hold right mouse to look. WASD move, E/Q up/down, Shift boost, scroll changes speed.
    /// With 'Collide' on, a ship-sized sphere stops you at walls so you can feel whether a gap is big enough.
    /// </summary>
    public class StructureFlyCam : MonoBehaviour
    {
        public float speed = 60f;
        public float boostMultiplier = 4f;
        public float lookSensitivity = 3f;
        public bool collide = true;
        [Tooltip("Roughly the player ship's half width.")]
        public float shipRadius = 4f;

        float yaw, pitch;

        void Start()
        {
            Vector3 e = transform.eulerAngles;
            yaw = e.y;
            pitch = e.x > 180f ? e.x - 360f : e.x;
        }

        void Update()
        {
            if (Input.GetMouseButton(1))
            {
                yaw += Input.GetAxis("Mouse X") * lookSensitivity;
                pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * lookSensitivity, -89f, 89f);
                transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            float scroll = Input.mouseScrollDelta.y;
            if (scroll != 0f) speed = Mathf.Clamp(speed * (1f + scroll * 0.1f), 2f, 2000f);

            Vector3 move = Vector3.zero;
            if (Input.GetKey(KeyCode.W)) move += transform.forward;
            if (Input.GetKey(KeyCode.S)) move -= transform.forward;
            if (Input.GetKey(KeyCode.D)) move += transform.right;
            if (Input.GetKey(KeyCode.A)) move -= transform.right;
            if (Input.GetKey(KeyCode.E)) move += Vector3.up;
            if (Input.GetKey(KeyCode.Q)) move -= Vector3.up;
            if (move == Vector3.zero) return;

            float s = speed * (Input.GetKey(KeyCode.LeftShift) ? boostMultiplier : 1f);
            Vector3 delta = move.normalized * s * Time.deltaTime;

            if (collide && Physics.SphereCast(transform.position, shipRadius, delta.normalized, out RaycastHit hit,
                                              delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
            {
                // Slide along the surface instead of stopping dead.
                delta = Vector3.ProjectOnPlane(delta, hit.normal);
                if (delta.sqrMagnitude < 1e-8f) return;
                if (Physics.SphereCast(transform.position, shipRadius, delta.normalized, out hit, delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
                    delta = delta.normalized * Mathf.Max(0f, hit.distance - 0.05f);
            }
            transform.position += delta;
        }
    }
}
