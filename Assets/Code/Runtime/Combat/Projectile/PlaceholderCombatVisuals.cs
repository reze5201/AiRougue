using UnityEngine;

namespace AiRougue.Runtime.Combat.Projectile
{
    /// <summary>
    /// 轻量战斗占位视觉工具（无碰撞体基础图形、AOE 扩散闪光、EditMode/PlayMode 安全销毁）。
    /// </summary>
    internal static class PlaceholderCombatVisuals
    {
        public static GameObject CreatePrimitive(PrimitiveType type, string name, Color color, Transform parent = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = string.IsNullOrEmpty(name) ? type.ToString() : name;
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                DestroyObject(col);
            }

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                Shader shader = Shader.Find("Standard");
                if (shader != null)
                {
                    Material mat = new Material(shader);
                    mat.color = color;
                    renderer.sharedMaterial = mat;
                }
            }

            return go;
        }

        public static void SpawnAoePulse(Vector3 position, float radius, Color color, float duration)
        {
            GameObject pulse = CreatePrimitive(PrimitiveType.Sphere, "AoePulseVfx", color, null);
            pulse.transform.position = new Vector3(position.x, 0.25f, position.z);
            float diameter = Mathf.Max(0.4f, radius * 2f);
            pulse.transform.localScale = new Vector3(diameter, 0.14f, diameter);
            DestroyAfter(pulse, Mathf.Max(0.05f, duration));
        }

        public static void DestroyAfter(GameObject target, float delaySeconds)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(target, Mathf.Max(0.01f, delaySeconds));
            }
            else
            {
                Object.DestroyImmediate(target);
            }
        }

        public static void DestroyObject(Object target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(target);
            }
            else
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}
