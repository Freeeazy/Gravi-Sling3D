using UnityEngine;

namespace GraviSling.Structures
{
    /// <summary>
    /// A hand-placed damage volume. Put it anywhere under a StructureGenerator or StructureAsteroidGenerator, move/rotate it with the normal
    /// transform tools, and every building cell inside it gets destroyed (cells on the rim get broken variants).
    /// Tunnel = straight cylinder along the transform's forward (blue) axis: the guaranteed fly-through channel.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class StructureDamageVolume : MonoBehaviour
    {
        public CarveShape shape = CarveShape.Tunnel;
        [Min(0.5f)] public float radius = 26f;
        [Tooltip("Capsule/Tunnel: total length along the forward axis. Make tunnels longer than the building is wide.")]
        [Min(0f)] public float length = 600f;
        [Tooltip("Random +- fraction of the radius per cell, for ragged rims.")]
        [Range(0f, 0.5f)] public float jaggedness = 0.15f;
        [Tooltip("Capsule/Tunnel: always clear the generator's 'Tunnel Clear Radius' around the axis, whatever the jaggedness.")]
        public bool guaranteeClearance = true;

        public CarveVolume ToCarveVolume(Transform space)
        {
            Vector3 fwd = transform.forward * (shape == CarveShape.Sphere ? 0f : length * 0.5f);
            Vector3 a = space.InverseTransformPoint(transform.position - fwd);
            Vector3 b = space.InverseTransformPoint(transform.position + fwd);
            float scale = Mathf.Max(0.0001f, space.lossyScale.x);

            CarveVolume v = new CarveVolume();
            v.shape = shape;
            v.a = a;
            v.b = b;
            v.radius = radius / scale;
            v.jaggedness = jaggedness;
            v.guaranteeClearance = guaranteeClearance && shape != CarveShape.Sphere;
            return v;
        }

        void OnEnable()
        {
            transform.hasChanged = false;
        }

        void OnValidate()
        {
            RequestRebuild();
        }

        void OnDisable()
        {
            RequestRebuild();
        }

#if UNITY_EDITOR
        void Update()
        {
            if (Application.isPlaying) return;
            if (transform.hasChanged)
            {
                transform.hasChanged = false;
                RequestRebuild();
            }
        }
#endif

        void RequestRebuild()
        {
            if (Application.isPlaying) return;
            ICarveHost host = GetComponentInParent<ICarveHost>();
            if (host != null) host.RequestEditorRebuild();
        }

        void OnDrawGizmos()
        {
            DrawShape(new Color(1f, 0.35f, 0.1f, 0.5f));
        }

        void OnDrawGizmosSelected()
        {
            DrawShape(new Color(1f, 0.6f, 0.1f, 1f));
        }

        void DrawShape(Color c)
        {
            Gizmos.color = c;
            Matrix4x4 old = Gizmos.matrix;
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);

            if (shape == CarveShape.Sphere)
            {
                Gizmos.DrawWireSphere(Vector3.zero, radius);
            }
            else
            {
                float h = length * 0.5f;
                const int seg = 32;
                for (int end = -1; end <= 1; end += 2)
                {
                    Vector3 prev = new Vector3(radius, 0f, end * h);
                    for (int i = 1; i <= seg; i++)
                    {
                        float a = i / (float)seg * Mathf.PI * 2f;
                        Vector3 p = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, end * h);
                        Gizmos.DrawLine(prev, p);
                        prev = p;
                    }
                    if (shape == CarveShape.Capsule) Gizmos.DrawWireSphere(new Vector3(0f, 0f, end * h), radius);
                }
                for (int i = 0; i < 4; i++)
                {
                    float a = i * Mathf.PI * 0.5f;
                    Vector3 off = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f);
                    Gizmos.DrawLine(off + Vector3.back * h, off + Vector3.forward * h);
                }
                Gizmos.DrawLine(Vector3.back * h, Vector3.forward * h);
            }

            Gizmos.matrix = old;
        }
    }
}
