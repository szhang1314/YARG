using UnityEngine;
using UnityEngine.Rendering;
using YARG.Gameplay.Player;
using YARG.Themes.NoteSkins;

namespace YARG.Gameplay.Visuals
{
    /// <summary>
    /// A textured quad that draws a note skin image in place of a theme note model.
    /// Lives inside a <see cref="NoteGroup"/>, so it's copied with the pooled note prefab: every field the copy
    /// needs is serialized, the materials and mesh are shared, and nothing is allocated per note.
    /// </summary>
    public class NoteSkinQuad : MonoBehaviour
    {
        private static readonly int _colorId = Shader.PropertyToID("_Color");
        private static readonly Color _missedUntinted = new(0.45f, 0.45f, 0.45f, 1f);

        // Fallback tilt if the track camera can't be found
        private const float DEFAULT_PITCH = 30f;

        private static MaterialPropertyBlock _propertyBlock;
        private static Mesh _quadMesh;

        [SerializeField]
        private NoteSkinSlot[] _slots;
        [SerializeField]
        private bool _flat;
        [SerializeField]
        private MeshRenderer _renderer;

        private TrackPlayer _player;

        private Material _material;
        private Vector2 _size;
        private bool _tint;
        private bool _missed;
        private bool _layoutDirty = true;
        private bool _colorSet;
        private Color _color;

        /// <summary>A unit quad in the XY plane, facing -Z (toward a camera that looks down +Z).</summary>
        private static Mesh QuadMesh
        {
            get
            {
                if (_quadMesh != null) return _quadMesh;

                _quadMesh = new Mesh
                {
                    name = "Note Skin Quad",
                    vertices = new[]
                    {
                        new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                        new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f)
                    },
                    uv = new[]
                    {
                        new Vector2(0f, 0f), new Vector2(1f, 0f),
                        new Vector2(0f, 1f), new Vector2(1f, 1f)
                    },
                    triangles = new[] { 0, 2, 1, 2, 3, 1 }
                };
                _quadMesh.RecalculateNormals();
                _quadMesh.RecalculateBounds();
                return _quadMesh;
            }
        }

        /// <summary>
        /// Builds the (inactive) quad under a note group. Only called while a note prefab is being created.
        /// </summary>
        public static NoteSkinQuad Create(Transform parent, NoteSkinGem gem, int layer)
        {
            var obj = new GameObject("Note Skin Quad")
            {
                layer = layer
            };
            obj.transform.SetParent(parent, false);

            obj.AddComponent<MeshFilter>().sharedMesh = QuadMesh;

            var meshRenderer = obj.AddComponent<MeshRenderer>();
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            var quad = obj.AddComponent<NoteSkinQuad>();
            quad._slots = gem.Slots;
            quad._flat = gem.Flat;
            quad._renderer = meshRenderer;

            obj.SetActive(false);
            return quad;
        }

        public bool HasSlot(int slot)
        {
            return _slots != null && slot >= 0 && slot < _slots.Length && _slots[slot].Normal != null;
        }

        private void OnEnable()
        {
            // The camera may have moved since this pooled note was last shown
            _layoutDirty = true;
        }

        /// <summary>
        /// Picks the image for a lane and star power state. Cheap when nothing changed, so it can run every frame.
        /// </summary>
        public void Apply(int slot, bool starPower, bool missed)
        {
            ref readonly var s = ref _slots[slot];

            bool useStarPowerImage = starPower && s.StarPower != null;
            var material = useStarPowerImage ? s.StarPower : s.Normal;
            var size = useStarPowerImage ? s.StarPowerSize : s.NormalSize;

            // Without an _sp image, star power is shown by tinting the normal image with the SP colour
            bool tint = starPower
                ? !useStarPowerImage || s.TintStarPower
                : s.TintNormal;

            if (tint != _tint || missed != _missed)
            {
                _tint = tint;
                _missed = missed;
                _colorSet = false;
            }

            if (material != _material)
            {
                _material = material;
                _renderer.sharedMaterial = material;
            }

            if (_layoutDirty || size != _size)
            {
                _size = size;
                _layoutDirty = false;
                UpdateLayout();
            }
        }

        /// <param name="noteColor">The colour the theme model would get (note, star power, activation or miss).</param>
        public void SetColor(Color noteColor)
        {
            var color = _tint ? noteColor : _missed ? _missedUntinted : Color.white;
            color.a = 1f;

            if (_colorSet && color == _color) return;
            _color = color;
            _colorSet = true;

            _propertyBlock ??= new MaterialPropertyBlock();
            _propertyBlock.SetColor(_colorId, color);
            _renderer.SetPropertyBlock(_propertyBlock);
        }

        private void UpdateLayout()
        {
            var t = transform;
            t.localScale = new Vector3(_size.x, _size.y, 1f);

            if (_flat)
            {
                // Lying on the highway, image top pointing down the track
                t.localRotation = Quaternion.Euler(90f, 0f, 0f);
                t.localPosition = new Vector3(0f, 0.01f, 0f);
                return;
            }

            // Stand the image up so it's parallel to the screen (like Clone Hero's sprites): tilt it by the track
            // camera's pitch, then lift it so its bottom edge sits on the highway.
            float pitch = DEFAULT_PITCH;
            if (_player == null) _player = GetComponentInParent<TrackPlayer>();
            if (_player != null && _player.TrackCamera != null)
            {
                var forward = _player.transform.InverseTransformDirection(_player.TrackCamera.transform.forward);
                pitch = Mathf.Atan2(-forward.y, forward.z) * Mathf.Rad2Deg;
            }

            t.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            t.localPosition = new Vector3(0f, 0.5f * _size.y * Mathf.Cos(pitch * Mathf.Deg2Rad) + 0.005f, 0f);
        }
    }
}
