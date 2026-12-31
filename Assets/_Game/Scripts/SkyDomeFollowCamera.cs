using UnityEngine;

namespace OpenWorldCar.World
{
    /// <summary>
    /// Keeps CloudDome / StarDome centered on the active camera in LateUpdate so the sky
    /// never shifts closer, clips farPlane, or reveals curved edges near map borders.
    /// </summary>
    [ExecuteAlways]
    public class SkyDomeFollowCamera : MonoBehaviour
    {
        private Camera cachedCamera;

        private void LateUpdate()
        {
            if (Application.isPlaying)
            {
                if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
                    cachedCamera = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();

                if (cachedCamera != null)
                    transform.position = cachedCamera.transform.position;
            }
        }
    }
}
