using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DigiPurity.UI
{
    public class SoundTestRoom
    {
        private class TrackEntry
        {
            public string DisplayName;
            public string Category;
            public AudioClip Clip;
        }

        private readonly List<TrackEntry> _tracks = new List<TrackEntry>();

        private int _selectedIndex;
        private int _scrollOffset;
        private int _playingIndex = -1;
        private bool _isLoaded;

        private AudioSource _audioSource;
        private AudioClip _sndMove;
        private AudioClip _sndSelect;
        private AudioClip _sndBack;
        private Texture2D _pixelTex;
        private Texture2D _cyanSoulTex;
        private float _inputCooldown;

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
            if (clips == null || clips.Length == 0)
            {
                return;
            }

            Array.Sort(clips, (AudioClip a, AudioClip b) =>
            {
                bool aIsVoice = a.name.StartsWith("snd_txt", StringComparison.OrdinalIgnoreCase);
                bool bIsVoice = b.name.StartsWith("snd_txt", StringComparison.OrdinalIgnoreCase);
                return (aIsVoice != bIsVoice)
                    ? (aIsVoice ? 1 : -1)
                    : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
            });

            foreach (AudioClip audioClip in clips)
            {
                if (audioClip != null)
                {
                    string category = CategorizeClip(audioClip.name);
                    _tracks.Add(new TrackEntry
                    {
                        DisplayName = audioClip.name,
                        Category = category,
                        Clip = audioClip
                    });
                }
            }
        }

        private static string CategorizeClip(string name)
        {
            string lower = name.ToLowerInvariant();
            if (lower.StartsWith("snd_txt"))
            {
                return "VOICE";
            }
            if (lower.Contains("door"))
            {
                return "SFX";
            }
            if (lower.Contains("battle") || lower.Contains("fight") || lower.Contains("enemyencounter"))
            {
                return "BATTLE";
            }
            if (lower.Contains("stockholm"))
            {
                return "ARCHIVE";
            }
            return "BGM";
        }

        public bool HandleInput(float dt, Action<AudioClip> playSfx, float bgmVolume)
        {
            if (_inputCooldown > 0f)
            {
                _inputCooldown -= dt;
                return false;
            }

            Keyboard kb = Keyboard.current;
            Gamepad gp = Gamepad.current;

            bool up = (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame))
                      || (gp != null && (gp.dpad.up.wasPressedThisFrame || gp.leftStick.up.wasPressedThisFrame));
            bool down = (kb != null && (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame))
                        || (gp != null && (gp.dpad.down.wasPressedThisFrame || gp.leftStick.down.wasPressedThisFrame));
            bool play = (kb != null && (kb.zKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame))
                        || (gp != null && (gp.buttonSouth.wasPressedThisFrame || gp.startButton.wasPressedThisFrame));
            bool stop = kb?.cKey.wasPressedThisFrame ?? false;
            bool exit = (kb != null && (kb.xKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
                        || (gp != null && (gp.buttonEast.wasPressedThisFrame || gp.selectButton.wasPressedThisFrame));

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
                else if (play)
                {
                    PlaySelectedTrack(bgmVolume);
                    playSfx?.Invoke(_sndSelect);
                    _inputCooldown = 0.15f;
                }
                else if (stop)
                {
                    if (_audioSource != null)
                    {
                        _audioSource.Stop();
                    }
                    _playingIndex = -1;
                    playSfx?.Invoke(_sndBack);
                    _inputCooldown = 0.15f;
                }
            }

            if (exit)
            {
                if (_audioSource != null)
                {
                    _audioSource.Stop();
                }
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
            if (_audioSource == null || _selectedIndex < 0 || _selectedIndex >= _tracks.Count)
            {
                return;
            }

            TrackEntry entry = _tracks[_selectedIndex];
            _audioSource.Stop();
            _audioSource.clip = entry.Clip;
            _audioSource.volume = bgmVolume;
            _audioSource.loop = entry.Category != "SFX" && entry.Category != "VOICE";
            _audioSource.Play();
            _playingIndex = _selectedIndex;
        }

        public void Draw(Font font)
        {
            if (font != null)
            {
                GUI.skin.font = font;
            }

            Rect rect = new Rect(46f, 118f, 548f, 304f);
            DrawBox(rect, 3);

            GUIStyle titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.3f, 0.95f, 0.9f) }
            };
            GUI.Label(new Rect(rect.x, rect.y + 10f, rect.width, 24f), "=== SOUND TEST ROOM ===", titleStyle);

            string nowPlaying = (_playingIndex >= 0 && _playingIndex < _tracks.Count && _audioSource != null && _audioSource.isPlaying)
                ? ("PLAYING: " + _tracks[_playingIndex].DisplayName + "  (" + FormatTime(_audioSource.time) + " / " + FormatTime(_tracks[_playingIndex].Clip.length) + ")")
                : "PLAYING: ---";

            GUIStyle playingStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(1f, 0.92f, 0.2f) }
            };
            GUI.Label(new Rect(rect.x + 12f, rect.y + 34f, rect.width - 24f, 20f), nowPlaying, playingStyle);

            GUI.color = new Color(1f, 1f, 1f, 0.35f);
            GUI.DrawTexture(new Rect(rect.x + 16f, rect.y + 56f, rect.width - 32f, 2f), _pixelTex);
            GUI.color = Color.white;

            GUIStyle rowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                wordWrap = false,
                alignment = TextAnchor.MiddleLeft
            };
            GUIStyle categoryStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleRight
            };

            float startY = rect.y + 64f;
            float rowHeight = 25f;
            float bobX = Mathf.Sin(Time.unscaledTime * 6.5f) * 2f;
            int endIdx = Mathf.Min(_tracks.Count, _scrollOffset + VisibleRows);

            for (int i = _scrollOffset; i < endIdx; i++)
            {
                int row = i - _scrollOffset;
                float y = startY + row * rowHeight;
                bool isSelected = i == _selectedIndex;
                bool isPlaying = i == _playingIndex && _audioSource != null && _audioSource.isPlaying;

                if (isSelected)
                {
                    if (_cyanSoulTex != null)
                    {
                        GUI.color = Color.white;
                        GUI.DrawTexture(new Rect(rect.x + 18f + bobX, y + 3f, 15f, 15f), _cyanSoulTex, ScaleMode.ScaleToFit);
                    }
                    rowStyle.normal.textColor = new Color(1f, 0.92f, 0.2f);
                    categoryStyle.normal.textColor = new Color(0.3f, 0.95f, 0.9f);
                }
                else if (isPlaying)
                {
                    rowStyle.normal.textColor = new Color(0.45f, 1f, 0.65f);
                    categoryStyle.normal.textColor = new Color(0.45f, 1f, 0.65f);
                }
                else
                {
                    rowStyle.normal.textColor = new Color(0.78f, 0.78f, 0.82f);
                    categoryStyle.normal.textColor = new Color(0.5f, 0.55f, 0.6f);
                }

                string prefix = isPlaying ? "> " : "  ";
                string label = $"{i + 1:00}. {prefix}{_tracks[i].DisplayName}";
                GUI.Label(new Rect(rect.x + 40f, y, rect.width - 130f, 22f), label, rowStyle);
                GUI.Label(new Rect(rect.x + rect.width - 92f, y + 1f, 72f, 20f), "[" + _tracks[i].Category + "]", categoryStyle);
            }

            if (_tracks.Count > VisibleRows)
            {
                GUIStyle countStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    alignment = TextAnchor.MiddleRight,
                    normal = { textColor = new Color(0.55f, 0.6f, 0.65f) }
                };
                GUI.Label(new Rect(rect.x, rect.y + rect.height - 24f, rect.width - 16f, 18f), $"{_selectedIndex + 1} / {_tracks.Count}", countStyle);
            }

            GUIStyle hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.55f, 0.55f, 0.6f) }
            };
            GUI.Label(new Rect(0f, 434f, 640f, 22f), "[Z/ENTER] Play    [C] Stop    [X/ESC] Exit", hintStyle);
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
            if (seconds < 0f)
            {
                seconds = 0f;
            }
            int mins = Mathf.FloorToInt(seconds / 60f);
            int secs = Mathf.FloorToInt(seconds % 60f);
            return $"{mins}:{secs:00}";
        }
    }
}
