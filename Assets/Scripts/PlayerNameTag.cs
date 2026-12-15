using Mirror;
using TMPro;
using UnityEngine;

/// <summary>
/// World-space name tag above OTHER players' cars. Added automatically by PlayerDelivery.
/// Shows nickname, level and whether the player is currently delivering.
/// </summary>
public class PlayerNameTag : MonoBehaviour
{
    public Vector3 offset = new Vector3(0f, 2.6f, 0f);
    public float fontSize = 3f;
    public float maxDistance = 80f;

    private TextMeshPro tmp;
    private PlayerDelivery pd;
    private Camera cam;
    private string lastText;

    private void Start()
    {
        var id = GetComponent<NetworkIdentity>();
        if (id != null && id.isLocalPlayer) { enabled = false; return; }

        pd = GetComponent<PlayerDelivery>();

        var go = new GameObject("NameTag");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = offset;

        tmp = go.AddComponent<TextMeshPro>();
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontSize = fontSize;
        tmp.fontStyle = FontStyles.Bold;
        tmp.richText = false;
        tmp.color = Color.white;
        tmp.outlineColor = new Color32(0, 0, 0, 255);
        tmp.outlineWidth = 0.25f;
        tmp.rectTransform.sizeDelta = new Vector2(20f, 4f);
    }

    private void LateUpdate()
    {
        if (tmp == null || pd == null) return;

        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        Transform t = tmp.transform;
        float dist = Vector3.Distance(cam.transform.position, t.position);
        tmp.enabled = dist < maxDistance;
        if (!tmp.enabled) return;

        // face the camera and keep a readable size at any distance
        t.rotation = cam.transform.rotation;
        float s = Mathf.Clamp(dist * 0.05f, 1f, 4f);
        t.localScale = Vector3.one * s;

        string name = string.IsNullOrEmpty(pd.nickname) ? "..." : pd.nickname;
        string text = name + "  |  Lv " + pd.syncedLevel + (pd.syncedStage != 0 ? "\nDelivering" : "");
        if (text != lastText)
        {
            tmp.text = text;
            lastText = text;
        }
    }
}
