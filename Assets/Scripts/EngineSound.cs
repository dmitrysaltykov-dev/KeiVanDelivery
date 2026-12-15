using Mirror;
using UnityEngine;

[RequireComponent(typeof(AudioSource))]
public class EngineSound : NetworkBehaviour
{
    [Header("Audio Clips")]
    public AudioClip engineStart;
    public AudioClip engineIdle;

    [Header("Settings")]
    public float minPitch = 0.8f;
    public float maxPitch = 1.5f;
    public float minVolume = 0.3f;
    public float maxVolume = 1f;

    [Header("Engine Tuning")]
    public float maxSpeedForPitch = 50f;   // km/h at which pitch is maximal

    private AudioSource source;
    private PlayerCarController car;

    private void Start()
    {
        source = GetComponent<AudioSource>();
        car = GetComponent<PlayerCarController>();

        if (engineIdle == null || car == null)
        {
            enabled = false;
            return;
        }

        source.loop = true;
        source.clip = engineIdle;

        if (isLocalPlayer)
        {
            source.spatialBlend = 0f;       // own engine = 2D sound
            source.Play();
            if (engineStart != null) source.PlayOneShot(engineStart);
        }
        else
        {
            source.spatialBlend = 1f;       // other players' cars = 3D sound
            source.rolloffMode = AudioRolloffMode.Linear;
            source.maxDistance = 30f;
            source.Play();
        }
    }

    private void Update()
    {
        // car.SpeedKmh works for local AND remote cars
        // (remote rigidbodies are kinematic, their rb.velocity is always 0)
        float speedPercent = Mathf.Clamp01(car.SpeedKmh / maxSpeedForPitch);
        float targetPitch = Mathf.Lerp(minPitch, maxPitch, speedPercent);
        float targetVolume;

        if (isLocalPlayer)
        {
            float load = Mathf.Abs(car.motorInput);
            targetPitch += load * 0.2f;
            targetVolume = Mathf.Lerp(minVolume, maxVolume, Mathf.Max(load, speedPercent * 0.5f));
        }
        else
        {
            // throttle of other players is not synced -> approximate by speed
            targetVolume = Mathf.Lerp(minVolume, maxVolume, Mathf.Clamp01(0.3f + speedPercent));
        }

        float k = Time.deltaTime * 5f;
        source.pitch = Mathf.Lerp(source.pitch, targetPitch, k);
        source.volume = Mathf.Lerp(source.volume, targetVolume, k);
    }
}
