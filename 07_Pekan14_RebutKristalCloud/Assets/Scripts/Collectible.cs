using Unity.Netcode;
using UnityEngine;

public enum CollectibleKind { Kristal = 0, KristalEmas = 1, Bom = 2, Petir = 3, Perisai = 4 }

// Objek yang diperebutkan. Server yang memunculkan, memeriksa pengambilan,
// dan menghapusnya; client hanya menampilkan dan memberi animasi.
public class Collectible : NetworkBehaviour
{
    public CollectibleKind Kind;

    // Poin skor yang diberikan saat diambil (power-up tidak memberi poin).
    public int Points => Kind switch
    {
        CollectibleKind.KristalEmas => 3,
        CollectibleKind.Bom => -2,
        CollectibleKind.Petir => 0,
        CollectibleKind.Perisai => 0,
        _ => 1,
    };

    public bool IsPowerUp => Kind == CollectibleKind.Petir || Kind == CollectibleKind.Perisai;

    public static Color KindColor(CollectibleKind k) => k switch
    {
        CollectibleKind.KristalEmas => new Color(1.00f, 0.80f, 0.20f),
        CollectibleKind.Bom => new Color(1.00f, 0.35f, 0.25f),
        CollectibleKind.Petir => new Color(1.00f, 0.95f, 0.30f),
        CollectibleKind.Perisai => new Color(0.45f, 1.00f, 0.75f),
        _ => new Color(0.35f, 0.85f, 1.00f),
    };

    private float phase;
    private Vector3 baseScale;
    private float spawnTime;

    public override void OnNetworkSpawn()
    {
        phase = Random.value * 10f;
        spawnTime = Time.time;
        var visual = transform.childCount > 0 ? transform.GetChild(0) : null;
        if (visual != null) baseScale = visual.localScale;
    }

    // Animasi muncul (membesar), berputar, dan naik-turun hanya untuk tampilan.
    private void Update()
    {
        var visual = transform.childCount > 0 ? transform.GetChild(0) : null;
        if (visual == null) return;
        float grow = Mathf.Clamp01((Time.time - spawnTime) / 0.35f);
        grow = 1f - (1f - grow) * (1f - grow);
        float pulse = 1f;
        if (Kind == CollectibleKind.Bom) pulse = 1f + 0.08f * Mathf.Sin(Time.time * 12f);
        else if (IsPowerUp) pulse = 1f + 0.12f * Mathf.Sin(Time.time * 5f + phase);
        visual.localScale = baseScale * grow * pulse;

        float tilt = Kind == CollectibleKind.Bom ? 0f : 45f;
        visual.localRotation = Quaternion.Euler(0f, (Time.time * 90f + phase * 36f) % 360f, 0f) *
                               Quaternion.Euler(tilt, 0f, tilt);
        visual.localPosition = new Vector3(0f, Mathf.Sin(Time.time * 3f + phase) * 0.15f, 0f);
    }
}
