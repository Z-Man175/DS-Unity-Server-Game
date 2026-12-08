using UnityEngine;

public class Sfx : MonoBehaviour
{
    public static Sfx I;

    [Header("Clips")]
    public AudioClip jump, step, hurt, death, pickup, win, lose, click, music;

    [Header("Volume")]
    [Range(0, 1)] public float sfxVolume = 0.8f;
    [Range(0, 1)] public float musicVolume = 0.3f;

    AudioSource[] pool;
    int next;

    void Awake()
    {
        I = this;

        pool = new AudioSource[8];                 // several voices so overlapping sounds don't cut each other off
        for (int i = 0; i < pool.Length; i++)
        {
            pool[i] = gameObject.AddComponent<AudioSource>();
            pool[i].playOnAwake = false;
            pool[i].spatialBlend = 0f;             // 2D: no distance fade in a 2D game
        }

        if (music != null)
        {
            var m = gameObject.AddComponent<AudioSource>();
            m.clip = music;
            m.loop = true;
            m.volume = musicVolume;
            m.spatialBlend = 0f;
            m.Play();
        }
    }

    public static void Play(AudioClip clip, float volume = 1f)
    {
        if (I == null || clip == null) return;
        var s = I.pool[I.next++ % I.pool.Length];
        s.pitch = Random.Range(0.95f, 1.05f);     // slight variation so repeats don't sound robotic
        s.PlayOneShot(clip, volume * I.sfxVolume);
    }

    public static void Jump() => Play(I ? I.jump : null);
    public static void Step() => Play(I ? I.step : null, 0.4f);
    public static void Hurt() => Play(I ? I.hurt : null);
    public static void Death() => Play(I ? I.death : null);
    public static void Pickup() => Play(I ? I.pickup : null);
    public static void Win() => Play(I ? I.win : null);
    public static void Lose() => Play(I ? I.lose : null);
    public static void Click() => Play(I ? I.click : null);
}