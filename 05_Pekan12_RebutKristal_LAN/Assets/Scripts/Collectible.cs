using Unity.Netcode;
using UnityEngine;

public enum CollectibleKind { Kristal = 0, KristalEmas = 1, Bom = 2 }

// Objek yang diperebutkan. Server yang memunculkan, memeriksa pengambilan,
// dan menghapusnya; client hanya menampilkan dan memberi animasi.
public class Collectible : NetworkBehaviour
{
    public CollectibleKind Kind;

    public int Points => Kind switch
    {
        CollectibleKind.KristalEmas => 3,
        CollectibleKind.Bom => -2,
        _ => 1,
    };

    private float phase;

    public override void OnNetworkSpawn()
    {
        phase = Random.value * 10f;
    }

    // Animasi berputar dan naik-turun hanya untuk tampilan (tidak disinkronkan).
    private void Update()
    {
        var visual = transform.childCount > 0 ? transform.GetChild(0) : null;
        if (visual == null) return;
        visual.localRotation = Quaternion.Euler(0f, (Time.time * 90f + phase * 36f) % 360f, 0f) *
                               Quaternion.Euler(Kind == CollectibleKind.Bom ? 0f : 45f, 0f, 45f);
        visual.localPosition = new Vector3(0f, Mathf.Sin(Time.time * 3f + phase) * 0.15f, 0f);
    }
}
