using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace BadApple
{
    /// <summary>
    /// Capa encima de todo el juego: el fondo del MV tapa la pantalla y
    /// las siluetas quedan transparentes, así que solo ahí se ve el juego.
    /// </summary>
    public class Overlay : MonoBehaviour
    {
        private MaskVideo video;
        private AudioSource audioSource;
        private Texture2D texture;
        private byte[] pixels;
        private GameObject canvasObject;
        private RawImage image;
        private AspectRatioFitter fitter;
        private RectTransform leftBar, rightBar;

        private string directory;
        private bool loaded;
        private bool failed;
        private bool activeWorld;
        private float clock;
        private int lastFrame = -1;

        public void Setup(string directory)
        {
            this.directory = directory;
        }

        private void LoadAssets()
        {
            string hdPath = Path.Combine(directory, "badapple-hd.bam");
            bool hd = File.Exists(hdPath);
            video = MaskVideo.Load(hd ? hdPath : Path.Combine(directory, "badapple.bam"));
            string musicPath = Path.Combine(directory, hd ? "badapple-hd.wav" : "badapple.wav");
            AudioClip music = File.Exists(musicPath) ? WavLoader.Load(musicPath) : null;
            loaded = true;

            texture = new Texture2D(video.Width, video.Height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            pixels = new byte[video.Width * video.Height * 4];

            canvasObject = new GameObject("BadAppleCanvas");
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000;

            var imageObject = new GameObject("Mask");
            imageObject.transform.SetParent(canvasObject.transform, false);
            image = imageObject.AddComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            Stretch(imageObject.GetComponent<RectTransform>());
            fitter = imageObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 4f / 3f;
            leftBar = MakeBar("LeftBar");
            rightBar = MakeBar("RightBar");

            if (music != null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.clip = music;
                audioSource.loop = true;
                audioSource.playOnAwake = false;
                audioSource.ignoreListenerPause = true;
                audioSource.spatialBlend = 0f;
            }

            ApplySettings();
        }

        private RectTransform MakeBar(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(canvasObject.transform, false);
            var bar = go.AddComponent<Image>();
            bar.color = Color.black;
            bar.raycastTarget = false;
            return go.GetComponent<RectTransform>();
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        public void ApplySettings()
        {
            var s = BadAppleMod.Settings;
            if (!loaded) return;
            fitter.enabled = !s.Stretch;
            if (s.Stretch) Stretch(image.rectTransform);
            leftBar.gameObject.SetActive(!s.Stretch);
            rightBar.gameObject.SetActive(!s.Stretch);
            lastFrame = -1;

            if (audioSource != null)
            {
                if (activeWorld && s.Music && !audioSource.isPlaying)
                {
                    audioSource.time = Mathf.Clamp(clock, 0f, audioSource.clip.length - 0.01f);
                    audioSource.Play();
                }
                else if (!s.Music && audioSource.isPlaying)
                {
                    audioSource.Stop();
                }
            }
        }

        private void Update()
        {
            bool inWorld = InWorld();
            if (!inWorld)
            {
                if (activeWorld && audioSource != null) audioSource.Pause();
                activeWorld = false;
                if (canvasObject != null && canvasObject.activeSelf) canvasObject.SetActive(false);
                return;
            }
            if (failed) return;
            if (!loaded)
            {
                try { LoadAssets(); }
                catch (Exception e) { failed = true; BadAppleMod.Instance.LogError("Could not load Bad Apple: " + e); return; }
            }
            if (!activeWorld)
            {
                activeWorld = true;
                canvasObject.SetActive(true);
                ApplySettings();
            }
            if (audioSource != null && audioSource.isPlaying)
                clock = audioSource.time % video.Duration;
            else
                clock = (clock + Time.unscaledDeltaTime) % video.Duration;

            if (audioSource != null)
                audioSource.volume = BadAppleMod.Settings.Volume / 10f * GameVolume();

            int frame = Mathf.Clamp((int)(clock * video.Fps), 0, video.FrameCount - 1);
            if (frame != lastFrame)
            {
                video.Decode(frame, pixels, BadAppleMod.Settings.Background);
                texture.LoadRawTextureData(pixels);
                texture.Apply(false);
                lastFrame = frame;
            }
            if (!BadAppleMod.Settings.Stretch) LayoutBars();
        }

        private void LayoutBars()
        {
            float screenAspect = (float)Screen.width / Screen.height;
            float side = Mathf.Max(0f, (1f - (4f / 3f) / screenAspect) / 2f);
            leftBar.anchorMin = Vector2.zero;
            leftBar.anchorMax = new Vector2(side, 1f);
            leftBar.offsetMin = leftBar.offsetMax = Vector2.zero;
            rightBar.anchorMin = new Vector2(1f - side, 0f);
            rightBar.anchorMax = Vector2.one;
            rightBar.offsetMin = rightBar.offsetMax = Vector2.zero;
        }

        private static bool InWorld()
        {
            var gm = GameManager.instance;
            if (gm == null || HeroController.instance == null || gm.IsMenuScene()) return false;
            return gm.gameState == GlobalEnums.GameState.PLAYING
                || gm.gameState == GlobalEnums.GameState.CUTSCENE;
        }

        private static float GameVolume()
        {
            var gm = GameManager.instance;
            if (gm == null || gm.gameSettings == null)
                return 1f;
            return gm.gameSettings.masterVolume / 10f;
        }

        private void OnDestroy()
        {
            if (texture != null) Destroy(texture);
            if (audioSource != null && audioSource.clip != null) Destroy(audioSource.clip);
        }
    }
}
