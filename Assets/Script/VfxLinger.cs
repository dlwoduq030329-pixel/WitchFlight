using UnityEngine;

// Presentation only: tweens a pooled particle VFX instance without editing its prefab.
// Scale follows an envelope (optional pop-in, optional shrink while fading); fading multiplies the alpha of live
// particles and slows playback so short-lived particles linger while they fade. Restores everything on disable.
public sealed class VfxLinger : MonoBehaviour
{
    private ParticleSystem[] systems;
    private Transform[] scaled;
    private Vector3[] baseScales;
    private float[] baseSpeeds;
    private ParticleSystem.Particle[] buffer;
    private float startedAt, scale = 1f, popSeconds, popPeak = 1f, holdSeconds, fadeSeconds, fadeEndScale = 1f, fadeSpeed = 1f;
    private float appliedAlpha = 1f;
    private bool fading, releaseWhenDone, emissionStopped, running;

    // Larger, longer impact: plays normally for holdSeconds, then slows down, fades out and returns to the pool.
    public static void Linger(GameObject view, float scale, float holdSeconds, float fadeSeconds, float fadePlaybackSpeed)
    {
        VfxLinger linger = Begin(view, scale);
        if (linger == null) return;
        linger.holdSeconds = Mathf.Max(0f, holdSeconds);
        linger.fadeSeconds = Mathf.Max(.01f, fadeSeconds);
        linger.fadeSpeed = Mathf.Clamp(fadePlaybackSpeed, .05f, 1f);
        linger.fading = linger.releaseWhenDone = true;
        linger.Apply(0f);
    }

    // Snaps in: 0 → peak → 1 over popSeconds.
    public static void Pop(GameObject view, float peak, float popSeconds)
    {
        VfxLinger linger = Begin(view, 1f);
        if (linger == null) return;
        linger.popPeak = Mathf.Max(1f, peak);
        linger.popSeconds = Mathf.Max(0f, popSeconds);
        linger.Apply(0f);
    }

    // Fades and shrinks from the current look, then returns the instance to the pool.
    public static void FadeOut(GameObject view, float seconds, float endScale)
    {
        if (view == null) return;
        if (seconds <= 0f) { MagicVfxPool.Release(view); return; }
        VfxLinger linger = view.GetComponent<VfxLinger>();
        float current = 1f;
        if (linger != null && linger.running && linger.scaled != null) current = linger.EnvelopeScale(Time.time - linger.startedAt);
        else linger = Begin(view, 1f);
        linger.startedAt = Time.time;
        linger.scale *= current;
        linger.popSeconds = linger.holdSeconds = 0f;
        linger.fadeSeconds = seconds;
        linger.fadeEndScale = Mathf.Clamp01(endScale);
        linger.fadeSpeed = 1f;
        linger.fading = linger.releaseWhenDone = true;
        linger.StopEmission();
    }

    private static VfxLinger Begin(GameObject view, float scale)
    {
        if (view == null) return null;
        VfxLinger linger = view.GetComponent<VfxLinger>();
        if (linger == null) linger = view.AddComponent<VfxLinger>();
        linger.enabled = true;
        linger.running = true;
        linger.Capture();
        linger.startedAt = Time.time;
        linger.scale = Mathf.Max(.01f, scale);
        linger.popSeconds = linger.holdSeconds = linger.fadeSeconds = 0f;
        linger.popPeak = linger.fadeEndScale = linger.fadeSpeed = linger.appliedAlpha = 1f;
        linger.fading = linger.releaseWhenDone = linger.emissionStopped = false;
        return linger;
    }

    private void Capture()
    {
        systems = GetComponentsInChildren<ParticleSystem>(true);
        baseSpeeds = new float[systems.Length];
        for (int i = 0; i < systems.Length; i++) baseSpeeds[i] = systems[i].main.simulationSpeed;
        // Scale the root, plus every emitter whose particle size ignores its parents (Local/Shape scaling).
        var list = new System.Collections.Generic.List<Transform> { transform };
        foreach (ParticleSystem system in systems)
            if (system.transform != transform && system.main.scalingMode != ParticleSystemScalingMode.Hierarchy && !list.Contains(system.transform))
                list.Add(system.transform);
        scaled = list.ToArray();
        baseScales = new Vector3[scaled.Length];
        for (int i = 0; i < scaled.Length; i++) baseScales[i] = scaled[i].localScale;
    }

    private float EnvelopeScale(float age)
    {
        float k = 1f;
        if (popSeconds > 0f && age < popSeconds)
        {
            float peakAt = popSeconds * .45f;
            k = age < peakAt ? popPeak * (1f - Mathf.Pow(1f - age / peakAt, 2f)) : Mathf.Lerp(popPeak, 1f, (age - peakAt) / (popSeconds - peakAt));
        }
        if (fading && fadeEndScale < 1f) k *= Mathf.Lerp(1f, fadeEndScale, FadeT(age));
        return k;
    }

    private float FadeT(float age) => fading ? Mathf.Clamp01((age - holdSeconds) / Mathf.Max(.01f, fadeSeconds)) : 0f;

    private void LateUpdate()
    {
        if (!running) return;
        float age = Time.time - startedAt;
        Apply(age);
        if (fading && releaseWhenDone && age >= holdSeconds + fadeSeconds) MagicVfxPool.Release(gameObject);
        else if (!fading && age >= popSeconds) enabled = false;
    }

    private void Apply(float age)
    {
        if (scaled == null) return;
        float k = scale * Mathf.Max(.001f, EnvelopeScale(age));
        for (int i = 0; i < scaled.Length; i++)
            if (scaled[i] != null) scaled[i].localScale = baseScales[i] * k;
        if (!fading) return;
        float t = FadeT(age);
        if (t <= 0f) return;
        if (!emissionStopped) StopEmission();
        for (int i = 0; i < systems.Length; i++)
            if (systems[i] != null) { var main = systems[i].main; main.simulationSpeed = baseSpeeds[i] * Mathf.Lerp(1f, fadeSpeed, Mathf.Clamp01(t * 4f)); }
        FadeParticles(1f - t);
    }

    private void StopEmission()
    {
        emissionStopped = true;
        foreach (ParticleSystem system in systems)
            if (system != null) system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
    }

    // Live particles keep their own colour animation; only their stored alpha is scaled by the change since last frame.
    private void FadeParticles(float alpha)
    {
        float ratio = appliedAlpha > .001f ? alpha / appliedAlpha : 0f;
        appliedAlpha = alpha;
        if (Mathf.Approximately(ratio, 1f)) return;
        foreach (ParticleSystem system in systems)
        {
            if (system == null) continue;
            int max = system.main.maxParticles;
            if (buffer == null || buffer.Length < max) buffer = new ParticleSystem.Particle[Mathf.Max(max, 64)];
            int count = system.GetParticles(buffer);
            for (int i = 0; i < count; i++)
            {
                Color32 color = buffer[i].startColor;
                color.a = (byte)Mathf.Clamp(Mathf.RoundToInt(color.a * ratio), 0, 255);
                buffer[i].startColor = color;
            }
            if (count > 0) system.SetParticles(buffer, count);
        }
    }

    private void OnDisable()
    {
        // A pooled instance may be rented later by an effect that does not tween it.
        bool wasRunning = running;
        running = false;
        if (!wasRunning || systems == null) return;
        for (int i = 0; i < systems.Length; i++)
            if (systems[i] != null) { var main = systems[i].main; main.simulationSpeed = baseSpeeds[i]; }
        for (int i = 0; i < scaled.Length; i++)
            if (scaled[i] != null) scaled[i].localScale = baseScales[i];
    }
}
