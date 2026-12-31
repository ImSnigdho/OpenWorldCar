using UnityEngine;

namespace OpenWorldCar.World
{
    /// <summary>
    /// Ultra-lightweight overhead cloud sky-plane drift (1 draw call, zero per-frame allocations).
    /// Scrolls the cloud shader's _BaseMap_ST.zw offset smoothly across the curved sky plane.
    /// </summary>
    public class CloudDrift : MonoBehaviour
    {
        [SerializeField] private Vector2 driftSpeed = new Vector2(0.0045f, 0.0022f);

        private MeshRenderer cachedRenderer;
        private MaterialPropertyBlock propBlock;
        private Vector2 uvOffset;
        private int baseMapStId;

        private void Awake()
        {
            cachedRenderer = GetComponent<MeshRenderer>();
            propBlock = new MaterialPropertyBlock();
            baseMapStId = Shader.PropertyToID("_BaseMap_ST");
        }

        private void Update()
        {
            if (cachedRenderer == null) return;
            float dt = Time.deltaTime;
            uvOffset.x = Mathf.Repeat(uvOffset.x + driftSpeed.x * dt, 1f);
            uvOffset.y = Mathf.Repeat(uvOffset.y + driftSpeed.y * dt, 1f);

            cachedRenderer.GetPropertyBlock(propBlock);
            propBlock.SetVector(baseMapStId, new Vector4(1f, 1f, uvOffset.x, uvOffset.y));
            cachedRenderer.SetPropertyBlock(propBlock);
        }
    }
}
