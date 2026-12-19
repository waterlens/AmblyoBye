using UnityEngine;
using UnityEngine.Rendering;

namespace AmblyoBye.Gabor
{
    /// <summary>
    /// The grey all around the viewer and the plane with the Gabor patches, 2 m in front of the head. It follows the position
    /// of the head but not its rotation, so that a degree of the pattern is a degree of the visual field.
    /// </summary>
    internal sealed class GaborStage : MonoBehaviour
    {
        // Beyond everything that the arena shows, within the far plane of the camera (1000 m).
        private const float DomeRadius = 100f;
        private const float ShortestVector = 1e-4f;
        // After the head has got the pose of this frame; the interaction toolkit uses 100.
        private const int FollowOrder = 200;

        private Material _domeMaterial;
        private Material _planeMaterial;
        private Mesh _domeMesh;
        private Mesh _planeMesh;
        private Renderer _dome;
        private Renderer _plane;
        private Camera _camera;
        private Transform _head;
        private Vector3 _direction = Vector3.forward;
        private Vector3 _up = Vector3.up;
        private int _frame;

        /// <summary>False without the shader: there is nothing to see then.</summary>
        public bool IsUsable => _plane != null;

        /// <summary>Hidden at first.</summary>
        public static GaborStage Create(Transform parent)
        {
            var host = new GameObject("Gabor Stage");
            host.transform.SetParent(parent, false);
            GaborStage stage = host.AddComponent<GaborStage>();
            stage.Build();
            return stage;
        }

        public void SetVisible(bool isVisible)
        {
            if (!IsUsable)
            {
                return;
            }

            _dome.enabled = isVisible;
            _plane.enabled = isVisible;
            if (isVisible)
            {
                Follow();
            }
        }

        /// <summary>The other eye sees the grey and nothing else.</summary>
        public void SetEye(GaborEye eye)
        {
            GaborShader.SetEye(_planeMaterial, eye);
        }

        /// <summary>Directions in world space, from the head to the pattern and to its upper edge.</summary>
        public void Place(Vector3 direction, Vector3 up)
        {
            if (direction.sqrMagnitude < ShortestVector)
            {
                return;
            }

            _direction = direction.normalized;
            Vector3 upright = Vector3.ProjectOnPlane(up, _direction);
            if (upright.sqrMagnitude < ShortestVector && TryGetHead())
            {
                upright = Vector3.ProjectOnPlane(_head.up, _direction);
            }

            _up = upright.sqrMagnitude < ShortestVector ? Vector3.up : upright.normalized;
            Follow();
        }

        /// <param name="cpd">Cycles per degree.</param>
        /// <param name="orientationDeg">0 = upright bars, then turning to the left (45 = from lower right to upper left).</param>
        /// <param name="flankerLambda">Distance of the flankers in wavelengths, 0 = no flankers.</param>
        public void SetPattern(float cpd, float orientationDeg, float flankerLambda)
        {
            GaborShader.SetPattern(_planeMaterial, cpd, orientationDeg, flankerLambda);
        }

        /// <summary>Seen in the frame being made, if called before it is rendered. The same for <see cref="Hide"/>.</summary>
        public void Show(float targetContrast, float flankerContrast)
        {
            GaborShader.SetContrast(_planeMaterial, targetContrast, flankerContrast);
        }

        public void Hide()
        {
            GaborShader.SetContrast(_planeMaterial, 0f, 0f);
        }

        /// <summary>The four fixation lines: 0 = invisible, 1 = 22 % brighter than the grey.</summary>
        public void SetFixation(float strength)
        {
            GaborShader.SetFixation(_planeMaterial, strength);
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
        }

        private void OnDestroy()
        {
            Destroy(_domeMaterial);
            Destroy(_planeMaterial);
            Destroy(_domeMesh);
            Destroy(_planeMesh);
        }

        [BeforeRenderOrder(FollowOrder)]
        private void OnBeforeRender()
        {
            if (!IsUsable || !_plane.enabled)
            {
                return;
            }

            Follow();
            _frame++;
            GaborShader.SetFrame(_domeMaterial, _frame);
            GaborShader.SetFrame(_planeMaterial, _frame);
        }

        private void Build()
        {
            if (!GaborShader.TryLoad(out Shader shader))
            {
                return;
            }

            _domeMaterial = GaborShader.CreateDomeMaterial(shader);
            _planeMaterial = GaborShader.CreatePlaneMaterial(shader);
            _domeMesh = CreateDome();
            _planeMesh = GaborShader.CreatePlane();
            _dome = CreatePart("Dome", _domeMesh, _domeMaterial, Vector3.zero);
            _plane = CreatePart("Plane", _planeMesh, _planeMaterial, new Vector3(0f, 0f, GaborShader.PlaneDistance));

            // Drawn before all that has a place in the room, the plane over the dome. Neither writes depth.
            _domeMaterial.renderQueue = (int)RenderQueue.Background;
            _planeMaterial.renderQueue = (int)RenderQueue.Background + 1;

            SetEye(GaborEye.Both);
            SetPattern(3f, 0f, 0f);
            Hide();
            SetFixation(0f);
            SetVisible(false);
        }

        private Renderer CreatePart(string partName, Mesh mesh, Material material, Vector3 position)
        {
            var part = new GameObject(partName) { layer = gameObject.layer };
            part.transform.SetParent(transform, false);
            part.transform.localPosition = position;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;

            MeshRenderer partRenderer = part.AddComponent<MeshRenderer>();
            partRenderer.sharedMaterial = material;
            partRenderer.shadowCastingMode = ShadowCastingMode.Off;
            partRenderer.receiveShadows = false;
            partRenderer.lightProbeUsage = LightProbeUsage.Off;
            partRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            partRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            return partRenderer;
        }

        // Every pixel gets the same grey, so nobody can see that the dome has corners.
        private static Mesh CreateDome()
        {
            var corners = new Vector3[8];
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = DomeRadius * new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1);
            }

            var mesh = new Mesh { name = "Gabor Dome", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(corners);
            mesh.SetTriangles(new[]
            {
                0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6,
                0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7,
                0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5,
            }, 0);
            return mesh;
        }

        private void Follow()
        {
            if (TryGetHead())
            {
                transform.SetPositionAndRotation(_head.position, Quaternion.LookRotation(_direction, _up));
            }
        }

        private bool TryGetHead()
        {
            if (_camera == null)
            {
                _camera = Camera.main;
                _head = _camera != null ? _camera.transform : null;
            }

            return _head != null;
        }
    }
}
