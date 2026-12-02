using System.Collections.Generic;
using UnityEngine;

public enum Sfx { Pickup, Gold, Bomb, PowerUp, Shield, Dash, Beep, Start, Win, Chat }

// Efek visual dan suara lokal (tidak disinkronkan; dipicu oleh RPC dari server):
// ledakan partikel, teks skor melayang, guncangan kamera, dan suara prosedural.
public class Fx : MonoBehaviour
{
    public static Fx Instance { get; private set; }

    public Material ParticleMaterial;   // diisi GameSetup (shader partikel additive)

    private readonly Dictionary<Sfx, AudioClip> clips = new();
    private AudioSource source;
    private readonly List<(Vector3 pos, string text, Color color, float t0)> floats = new();
    private float shake;
    private Vector3 camBase;
    private bool camBaseSet;

    private void Awake()
    {
        Instance = this;
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.volume = 0.55f;
        BuildClips();
    }

    // ================= Suara prosedural =================

    private void BuildClips()
    {
        clips[Sfx.Pickup] = Tone("pickup", 0.12f, t => 880f + 900f * t, 0.5f);
        clips[Sfx.Gold] = Arp("gold", new[] { 784f, 988f, 1319f }, 0.07f);
        clips[Sfx.Bomb] = Noise("bomb", 0.45f);
        clips[Sfx.PowerUp] = Arp("power", new[] { 523f, 659f, 784f, 1047f }, 0.06f);
        clips[Sfx.Shield] = Tone("shield", 0.25f, t => 300f + 200f * Mathf.Sin(t * 30f), 0.5f);
        clips[Sfx.Dash] = Tone("dash", 0.12f, t => 500f - 300f * t, 0.35f, noise: 0.5f);
        clips[Sfx.Beep] = Tone("beep", 0.12f, _ => 660f, 0.45f);
        clips[Sfx.Start] = Tone("start", 0.35f, _ => 990f, 0.5f);
        clips[Sfx.Win] = Arp("win", new[] { 523f, 659f, 784f, 659f, 784f, 1047f }, 0.11f);
        clips[Sfx.Chat] = Tone("chat", 0.08f, t => 1200f + 400f * t, 0.3f);
    }

    private const int Rate = 44100;

    private static AudioClip Tone(string name, float dur, System.Func<float, float> freq, float vol, float noise = 0f)
    {
        int n = (int)(Rate * dur);
        var data = new float[n];
        double phase = 0;
        var rng = new System.Random(name.GetHashCode());
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / n;
            phase += 2 * Mathf.PI * freq(t) / Rate;
            float env = Mathf.Min(1f, i / (Rate * 0.005f)) * (1f - t) * (1f - t);
            float sq = Mathf.Sign(Mathf.Sin((float)phase)) * 0.35f + Mathf.Sin((float)phase) * 0.65f;
            float nz = (float)(rng.NextDouble() * 2 - 1) * noise;
            data[i] = (sq * (1f - noise) + nz) * env * vol;
        }
        var clip = AudioClip.Create(name, n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip Arp(string name, float[] notes, float step)
    {
        int per = (int)(Rate * step);
        var data = new float[per * notes.Length + Rate / 10];
        for (int k = 0; k < notes.Length; k++)
        {
            double phase = 0;
            for (int i = 0; i < per * 2 && k * per + i < data.Length; i++)
            {
                float t = (float)i / (per * 2);
                phase += 2 * Mathf.PI * notes[k] / Rate;
                data[k * per + i] += Mathf.Sin((float)phase) * (1f - t) * 0.35f;
            }
        }
        var clip = AudioClip.Create(name, data.Length, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip Noise(string name, float dur)
    {
        int n = (int)(Rate * dur);
        var data = new float[n];
        var rng = new System.Random(7);
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / n;
            float w = (float)(rng.NextDouble() * 2 - 1);
            lp += (w - lp) * (0.25f * (1f - t) + 0.02f);       // derau yang makin "berat"
            float boom = Mathf.Sin(2 * Mathf.PI * (90f - 50f * t) * i / Rate);
            data[i] = (lp * 0.8f + boom * 0.5f) * Mathf.Pow(1f - t, 2f) * 0.9f;
        }
        var clip = AudioClip.Create(name, n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    public void Play(Sfx s, float volume = 1f)
    {
        if (clips.TryGetValue(s, out var c)) source.PlayOneShot(c, volume);
    }

    // ================= Efek visual =================

    public void PlayEffect(Vector3 pos, FxKind kind, int value, bool isLocalPlayer)
    {
        switch (kind)
        {
            case FxKind.Pickup:
                var col = value >= 3 ? Collectible.KindColor(CollectibleKind.KristalEmas)
                                     : Collectible.KindColor(CollectibleKind.Kristal);
                Burst(pos, col, value >= 3 ? 40 : 22, value >= 3 ? 5.5f : 4f);
                FloatText(pos, $"+{value}", col);
                Play(value >= 3 ? Sfx.Gold : Sfx.Pickup, isLocalPlayer ? 1f : 0.45f);
                break;
            case FxKind.Bomb:
                Burst(pos, new Color(1f, 0.45f, 0.15f), 60, 8f);
                Burst(pos, new Color(0.25f, 0.25f, 0.25f), 25, 3f);
                FloatText(pos, $"{value}", new Color(1f, 0.4f, 0.35f));
                Play(Sfx.Bomb, isLocalPlayer ? 1f : 0.6f);
                if (isLocalPlayer) Shake(0.45f);
                break;
            case FxKind.ShieldBlock:
                Burst(pos, Collectible.KindColor(CollectibleKind.Perisai), 45, 6f);
                FloatText(pos, "DITAHAN!", Collectible.KindColor(CollectibleKind.Perisai));
                Play(Sfx.Shield);
                break;
            case FxKind.PowerUp:
                var k = (CollectibleKind)value;
                Burst(pos, Collectible.KindColor(k), 50, 6f);
                FloatText(pos, k == CollectibleKind.Petir ? "CEPAT!" : "PERISAI!", Collectible.KindColor(k));
                Play(Sfx.PowerUp, isLocalPlayer ? 1f : 0.5f);
                break;
            case FxKind.Dash:
                Burst(pos, new Color(0.8f, 0.9f, 1f), 14, 2.5f);
                Play(Sfx.Dash, isLocalPlayer ? 0.9f : 0.35f);
                break;
        }
    }

    public void Burst(Vector3 pos, Color color, int count, float speed)
    {
        if (ParticleMaterial == null) return;
        var go = new GameObject("FxBurst");
        go.transform.position = pos + Vector3.up * 0.3f;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.2f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.32f);
        main.startColor = color;
        main.gravityModifier = 0.6f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var emission = ps.emission;
        emission.rateOverTime = 0;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.2f;
        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1, 1, 0));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = ParticleMaterial;
        ps.Play();
    }

    public void FloatText(Vector3 pos, string text, Color color)
    {
        floats.Add((pos + Vector3.up * 1.2f, text, color, Time.time));
    }

    public void Shake(float amount) => shake = Mathf.Max(shake, amount);

    private void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null) return;
        if (!camBaseSet) { camBase = cam.transform.position; camBaseSet = true; }
        if (shake > 0f)
        {
            cam.transform.position = camBase + Random.insideUnitSphere * shake * 0.5f;
            shake = Mathf.Max(0f, shake - Time.deltaTime * 1.5f);
            if (shake == 0f) cam.transform.position = camBase;
        }
    }

    // Dipanggil NetworkMenu saat kamera berpindah antara mode menu dan mode main.
    public void SetCameraBase(Vector3 p) { camBase = p; camBaseSet = true; }

    private void OnGUI()
    {
        var cam = Camera.main;
        if (cam == null || NetworkMenu.LabelStyle == null) return;
        var style = new GUIStyle(NetworkMenu.LabelStyle)
        {
            fontSize = Mathf.RoundToInt(26 * NetworkMenu.UiScale),
            alignment = TextAnchor.MiddleCenter,
        };
        for (int i = floats.Count - 1; i >= 0; i--)
        {
            var (pos, text, color, t0) = floats[i];
            float t = Time.time - t0;
            if (t > 1.1f) { floats.RemoveAt(i); continue; }
            Vector3 s = cam.WorldToScreenPoint(pos + Vector3.up * t * 1.6f);
            if (s.z <= 0f) continue;
            var rect = new Rect(s.x - 100f, Screen.height - s.y - 20f, 200f, 40f);
            var old = GUI.color;
            float a = 1f - Mathf.Clamp01((t - 0.6f) / 0.5f);
            GUI.color = new Color(0f, 0f, 0f, a * 0.8f);
            GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), text, style);
            GUI.color = new Color(color.r, color.g, color.b, a);
            GUI.Label(rect, text, style);
            GUI.color = old;
        }
    }
}
