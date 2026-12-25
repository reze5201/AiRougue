using AiRougue.Core.V4.OpenWorld;
using UnityEngine;

namespace AiRougue.Runtime.V4.Combat
{
    /// <summary>
    /// 地上可拾取词条/绑定词组/清洗液/法则掉落物表现。
    /// </summary>
    public sealed class V4LootPickupActor : MonoBehaviour
    {
        public V4LootDrop Drop;
        public string DisplayLabel;
        private float bobPhase;
        private Vector3 basePos;

        public void Setup(V4LootDrop drop, string label, Color glowColor, Vector3 worldPos)
        {
            Drop = drop;
            DisplayLabel = label;
            basePos = new Vector3(worldPos.x, 0.42f, worldPos.z);
            transform.position = basePos;
            bobPhase = UnityEngine.Random.Range(0f, 6.28f);

            GameObject gem = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gem.name = "LootCrystal";
            gem.transform.SetParent(transform, false);
            gem.transform.localScale = new Vector3(0.46f, 0.46f, 0.46f);
            gem.transform.localRotation = Quaternion.Euler(45f, 45f, 0f);
            Collider col = gem.GetComponent<Collider>();
            if (col != null) Destroy(col);
            Renderer r = gem.GetComponent<Renderer>();
            if (r != null)
            {
                Shader sh = Shader.Find("Standard");
                Material m = new Material(sh);
                m.color = glowColor;
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", glowColor * 0.75f);
                r.sharedMaterial = m;
            }
        }

        private void Update()
        {
            bobPhase += Time.deltaTime * 3.5f;
            transform.position = basePos + new Vector3(0f, Mathf.Sin(bobPhase) * 0.14f, 0f);
            transform.Rotate(0f, 90f * Time.deltaTime, 0f);
        }
    }
}
