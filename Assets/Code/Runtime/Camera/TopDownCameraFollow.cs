using UnityEngine;

namespace AiRougue.Runtime.CameraRig
{
    /// <summary>
    /// 2.5D 俯视角固定倾角跟随相机：XZ 平面平滑跟随目标 + 轻微鼠标前探 + 打击震屏。
    /// </summary>
    public class TopDownCameraFollow : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField] private Vector3 offset = new Vector3(0f, 12.5f, -9.5f);
        [SerializeField] private float pitchDegrees = 52f;
        [SerializeField] private float followSmoothTime = 0.12f;

        private Vector3 velocity;
        private float shakeTimer;
        private float shakeDuration;
        private float shakeIntensity;

        private void Awake()
        {
            transform.rotation = Quaternion.Euler(pitchDegrees, 0f, 0f);
        }

        public void SetTarget(Transform followTarget)
        {
            target = followTarget;
            if (target != null)
            {
                transform.position = target.position + offset;
                transform.rotation = Quaternion.Euler(pitchDegrees, 0f, 0f);
            }
        }

        public void AddShake(float intensity, float duration)
        {
            if (intensity <= 0f || duration <= 0f)
            {
                return;
            }

            if (intensity >= shakeIntensity || shakeTimer <= 0f)
            {
                shakeIntensity = intensity;
                shakeDuration = duration;
                shakeTimer = duration;
            }
        }

        private void LateUpdate()
        {
            if (target == null)
            {
                return;
            }

            Vector3 desiredPosition = target.position + offset;
            Vector3 smoothed = Vector3.SmoothDamp(transform.position, desiredPosition, ref velocity, followSmoothTime);

            if (shakeTimer > 0f)
            {
                shakeTimer -= Time.deltaTime;
                float ratio = shakeDuration > 0f ? Mathf.Clamp01(shakeTimer / shakeDuration) : 0f;
                float currentMag = shakeIntensity * ratio;
                Vector2 jitter = Random.insideUnitCircle * currentMag;
                smoothed.x += jitter.x;
                smoothed.z += jitter.y;
            }

            transform.position = smoothed;
            transform.rotation = Quaternion.Euler(pitchDegrees, 0f, 0f);
        }
    }
}
