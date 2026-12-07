using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using DigiPurity.Core;

namespace DigiPurity.UI
{
    /// <summary>
    /// Secret Undertale-style Sound Test Room accessible only by typing "soundtest"
    /// on the main menu. Automatically discovers all AudioClips under Resources/Audio.
    /// </summary>
    public class SoundTestRoom
    {
        private class TrackEntry
        {
            public string DisplayName;
            public string Category;
            public AudioClip Clip;
        }

        private readonly List<TrackEntry> _tracks = new List<TrackEntry>();
        private int _selectedIndex = 0;
        private int _scrollOffset = 0;
        private int _playingIndex = -1;
        private bool _isLoaded = false;

        private AudioSource _audioSource;
        private AudioClip _sndMove;
        private AudioClip _sndSelect;
        private AudioClip _sndBack;
        private Texture2D _pixelTex;
        private Texture2D _cyanSoulTex;

        private float _inputCooldown = 0f;
        private const int VisibleRows = 9;

        public void Initialize(AudioSource sharedBgmSource, AudioClip sndMove, AudioClip sndSelect, AudioClip sndBack, Texture2D pixelTex, Texture2D cyanSoulTex)
        {
            _audioSource = sharedBgmSource;
            _sndMove = sndMove;
            _sndSelect = sndSelect;
            _sndBack = sndBack;
            _pixelTex = pixelTex;
            _cyanSoulTex = cyanSoulTex;

            if (!_isLoaded)
            {
                LoadAllTracks();
                _isLoaded = true;
            }
        }

        public void Open()
        {
            if (!_isLoaded)
            {
                LoadAllTracks();
                _isLoaded = true;
            }

            if (_audioSource != null)
            {
                _audioSource.Stop();
                _audioSource.loop = true;
            }
            _playingIndex = -1;
            _selectedIndex = 0;
            _scrollOffset = 0;
            _inputCooldown = 0.2f;
        }

        private void LoadAllTracks()
        {
            _tracks.Clear();
            AudioClip[] clips = Resources.LoadAll<AudioClip>("Audio");
            if (clips == null || clips.Length == 0) return;

            // Sort alphabetically by name, keeping music tracks before short voice blips
            Array.Sort(clips, (a, b) =>
            {
                bool aBlip = a.name.StartsWith("snd_txt", StringComparison.OrdinalIgnoreCase);
                bool bBlip = b.name.StartsWith("snd_txt", StringComparison.OrdinalIgnoreCase);
                if (aBlip != bBlip) return aBlip ? 1 : -1;
                return string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
            });

            foreach (var clip in clips)
            {
                if (clip == null) continue;
                string cat = CategorizeClip(clip.name);
                _tracks.Add(new TrackEntry
                {
                    DisplayName = clip.name,
                    Category = cat,
                    Clip = clip
                });
            }
        }

        private static string CategorizeClip(string name)
        {
            string lower = name.ToLowerInvariant();
            if (lower.StartsWith("snd_txt")) return "VOICE";
            if (lower.Contains("door")) return "SFX";
            if (lower.Contains("battle") || lower.Contains("fight") || lower.Contains("enemyencounter")) return "BATTLE";
            if (lower.Contains("stockholm")) return "ARCHIVE";
            return "BGM";
        }

        /// <summary>
        /// Processes Sound Test input. Returns true if the user wants to exit back to the Main Menu.
        /// </summary>
        public bool HandleInput(float dt, Action<AudioClip> playSfx, float bgmVolume)
        {
            if (_inputCooldown > 0f)
            {
                _inputCooldown -= dt;
                return false;
            }

            var kb = Keyboard.current;
            var pad = Gamepad.current;

            bool up = (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame)) ||
                      (pad != null && (pad.dpad.up.wasPressedThisFrame || pad.leftStick.up.wasPressedThisFrame));
            bool down = (kb != null && (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame)) ||
                        (pad != null && (pad.dpad.down.wasPressedThisFrame || pad.leftStick.down.wasPressedThisFrame));
            bool confirm = (kb != null && (kb.zKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)) ||
                           (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame));
            bool stopKey = (kb != null && kb.cKey.wasPressedThisFrame);
            bool cancel = (kb != null && (kb.xKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)) ||
                          (pad != null && (pad.buttonEast.wasPressedThisFrame || pad.selectButton.wasPressedThisFrame));

            if (_tracks.Count > 0)
            {
                if (up)
                {
                    _selectedIndex = (_selectedIndex - 1 + _tracks.Count) % _tracks.Count;
                    UpdateScroll();
                    playSfx?.Invoke(_sndMove);
                    _inputCooldown = 0.11f;
                }
                else if (down)
                {
                    _selectedIndex = (_selectedIndex + 1) % _tracks.Count;
                    UpdateScroll();
                    playSfx?.Invoke(_sndMove);
                    _inputCooldown = 0.11f;
                }
                else if (confirm)
                {
                    PlaySelectedTrack(bgmVolume);
                    playSfx?.Invoke(_sndSelect);
                    _inputCooldown = 0.15f;
                }
                else if (stopKey)
                {
                    if (_audioSource != null) _audioSource.Stop();
                    _playingIndex = -1;
                    playSfx?.Invoke(_sndBack);
                    _inputCooldown = 0.15f;
                }
            }

            if (cancel)
            {
                if (_audioSource != null) _audioSource.Stop();
                _playingIndex = -1;
                playSfx?.Invoke(_sndBack);
                return true;
            }

            return false;
        }

        private void UpdateScroll()
        {
            if (_selectedIndex < _scrollOffset)
            {
                _scrollOffset = _selectedIndex;
            }
            else if (_selectedIndex >= _scrollOffset + VisibleRows)
            {
                _scrollOffset = _selectedIndex - VisibleRows + 1;
            }
        }

        private void PlaySelectedTrack(float bgmVolume)
        {
            if (_audioSource == null || _selectedIndex < 0 || _selectedIndex >= _tracks.Count) return;

            var track = _tracks[_selectedIndex];
            _audioSource.Stop();
            _audioSource.clip = track.Clip;
            _audioSource.volume = bgmVolume;
            _audioSource.loop = (track.Category != "SFX" && track.Category != "VOICE");
            _audioSource.Play();
            _playingIndex = _selectedIndex;
        }

        public void Draw(Font font)
        {
            if (font != null) GUI.skin.font = font;

            // Main Sound Test Box
            Rect boxRect = new Rect(46f, 118f, 548f, 304f);
            DrawBox(boxRect, 3);

            var headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.3f, 0.95f, 0.9f) }
            };
            GUI.Label(new Rect(boxRect.x, boxRect.y + 10f, boxRect.width, 24f), "=== SOUND TEST ROOM ===", headerStyle);

            // Now Playing Bar
            string nowPlaying = (_playingIndex >= 0 && _playingIndex < _tracks.Count && _audioSource != null && _audioSource.isPlaying)
                ? $"PLAYING: {_tracks[_playingIndex].DisplayName}  ({FormatTime(_audioSource.time)} / {FormatTime(_tracks[_playingIndex].Clip.length)})"
                : "PLAYING: ---";

            var npStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.92f, 0.2f) }
            };
            GUI.Label(new Rect(boxRect.x + 12f, boxRect.y + 34f, boxRect.width - 24f, 20f), nowPlaying, npStyle);

            // Divider line
            GUI.color = new Color(1f, 1f, 1f, 0.35f);
            GUI.DrawTexture(new Rect(boxRect.x + 16f, boxRect.y + 56f, boxRect.width - 32f, 2f), _pixelTex);
            GUI.color = Color.white;

            // Track List
            var rowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                wordWrap = false,
                alignment = TextAnchor.MiddleLeft
            };

            var tagStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleRight
            };

            float startY = boxRect.y + 64f;
            float stepY = 25f;
            float heartBobX = Mathf.Sin(Time.unscaledTime * 6.5f) * 2f;

            int endIdx = Mathf.Min(_tracks.Count, _scrollOffset + VisibleRows);
            for (int i = _scrollOffset; i < endIdx; i++)
            {
                int row = i - _scrollOffset;
                float y = startY + (row * stepY);
                bool isSelected = (i == _selectedIndex);
                bool isPlaying = (i == _playingIndex && _audioSource != null && _audioSource.isPlaying);

                if (isSelected)
                {
                    if (_cyanSoulTex != null)
                    {
                        GUI.color = Color.white;
                        GUI.DrawTexture(new Rect(boxRect.x + 18f + heartBobX, y + 3f, 15f, 15f), _cyanSoulTex, ScaleMode.ScaleToFit);
                    }
                    rowStyle.normal.textColor = new Color(1f, 0.92f, 0.2f);
                    tagStyle.normal.textColor = new Color(0.3f, 0.95f, 0.9f);
                }
                else if (isPlaying)
                {
                    rowStyle.normal.textColor = new Color(0.45f, 1f, 0.65f);
                    tagStyle.normal.textColor = new Color(0.45f, 1f, 0.65f);
                }
                else
                {
                    rowStyle.normal.textColor = new Color(0.78f, 0.78f, 0.82f);
                    tagStyle.normal.textColor = new Color(0.5f, 0.55f, 0.6f);
                }

                string prefix = isPlaying ? "> " : "  ";
                string label = $"{(i + 1):00}. {prefix}{_tracks[i].DisplayName}";
                GUI.Label(new Rect(boxRect.x + 40f, y, boxRect.width - 130f, 22f), label, rowStyle);
                GUI.Label(new Rect(boxRect.x + boxRect.width - 92f, y + 1f, 72f, 20f), $"[{_tracks[i].Category}]", tagStyle);
            }

            // Scroll indicator
            if (_tracks.Count > VisibleRows)
            {
                var scrollStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    alignment = TextAnchor.MiddleRight,
                    normal = { textColor = new Color(0.55f, 0.6f, 0.65f) }
                };
                GUI.Label(new Rect(boxRect.x, boxRect.y + boxRect.height - 24f, boxRect.width - 16f, 18f),
                    $"{_selectedIndex + 1} / {_tracks.Count}", scrollStyle);
            }

            // Bottom Prompt
            var promptStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.55f, 0.55f, 0.6f) }
            };
            GUI.Label(new Rect(0f, 434f, 640f, 22f), "[Z/ENTER] Play    [C] Stop    [X/ESC] Exit", promptStyle);
        }

        private void DrawBox(Rect rect, int borderWidth)
        {
            GUI.color = Color.black;
            GUI.DrawTexture(rect, _pixelTex);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, borderWidth), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y + rect.height - borderWidth, rect.width, borderWidth), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y, borderWidth, rect.height), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x + rect.width - borderWidth, rect.y, borderWidth, rect.height), _pixelTex);
        }

        private static string FormatTime(float seconds)
        {
            if (seconds < 0f) seconds = 0f;
            int mins = Mathf.FloorToInt(seconds / 60f);
            int secs = Mathf.FloorToInt(seconds % 60f);
            return $"{mins}:{secs:00}";
        }
    }
}
