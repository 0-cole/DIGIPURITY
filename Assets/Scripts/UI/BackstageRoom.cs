using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DigiPurity.UI
{
    /// <summary>
    /// Lowkey retro DOS / old-PC terminal Backstage archive.
    /// Supports typed commands ('sprites', 'music', sprite names, track names/numbers, 'back', 'exit'),
    /// fax-style top-to-bottom progressive image loading (1.25s), playable sprite animations,
    /// and a clickable/mouse-scrubbable retro audio file player.
    /// </summary>
    public class BackstageRoom
    {
        private enum DirMode
        {
            Root,
            Sprites,
            Music
        }

        private class SpriteClip
        {
            public string Label;
            public Texture2D StripTexture;
            public int StripFrameCount;
            public Texture2D[] FrameTextures;
            public float Fps;

            public int TotalFrames => StripTexture != null
                ? Mathf.Max(1, StripFrameCount)
                : (FrameTextures != null ? FrameTextures.Length : 0);

            public bool IsAnimatable => TotalFrames > 1;
        }

        private class GalleryEntry
        {
            public string Key;
            public string DisplayName;
            public string[] Aliases;
            public string Description;
            public List<SpriteClip> Clips = new List<SpriteClip>();
        }

        private class TrackEntry
        {
            public string DisplayName;
            public string Category;
            public AudioClip Clip;
        }

        private readonly SoundTestRoom _soundTestRoom;
        private readonly List<GalleryEntry> _entries = new List<GalleryEntry>();
        private readonly List<TrackEntry> _tracks = new List<TrackEntry>();
        private readonly List<string> _terminalLog = new List<string>();
        private readonly Dictionary<Texture2D, Rect> _tightUvCache = new Dictionary<Texture2D, Rect>();
        private static readonly char[] SpinnerFrames = new[] { '|', '/', '-', '\\' };

        private DirMode _mode = DirMode.Root;
        private string _inputBuffer = string.Empty;
        private bool _assetsLoaded;

        // Active Sprite viewer state (fax-machine progressive load)
        private GalleryEntry _activeSprite;
        private int _activeClipIndex;
        private float _faxProgress = 1f;
        private const float FaxLoadDuration = 1.25f;
        private float _faxBlipTimer;
        private bool _isPlayingAnim;
        private float _animTimer;
        private int _currentFrame;

        // Active Music browser & player state
        private int _highlightedTrack = -1;
        private int _musicScrollOffset;
        private TrackEntry _activeTrack;
        private bool _isTrackPaused;
        private bool _isScrubbingTimeline;
        private float _lastBgmVolume = 0.5f;
        private const int MusicVisibleRows = 6;

        // Audio / textures
        private AudioSource _bgmSource;
        private AudioClip _sndMove;
        private AudioClip _sndSelect;
        private AudioClip _sndBack;
        private AudioClip _sndKeyBlip;
        private Texture2D _pixelTex;
        private Texture2D _cyanSoulTex;
        private Texture2D[] _staticFrames;
        private float _inputCooldown;

        public BackstageRoom(SoundTestRoom sharedSoundTest)
        {
            _soundTestRoom = sharedSoundTest;
        }

        public void Initialize(AudioSource sharedBgmSource, AudioClip sndMove, AudioClip sndSelect, AudioClip sndBack, Texture2D pixelTex, Texture2D cyanSoulTex, Texture2D[] tvStaticFrames = null, AudioClip sndKeyBlip = null)
        {
            _bgmSource = sharedBgmSource;
            _sndMove = sndMove;
            _sndSelect = sndSelect;
            _sndBack = sndBack;
            _sndKeyBlip = sndKeyBlip != null ? sndKeyBlip : sndMove;
            _pixelTex = pixelTex;
            _cyanSoulTex = cyanSoulTex;
            _staticFrames = tvStaticFrames;
            _soundTestRoom?.Initialize(sharedBgmSource, sndMove, sndSelect, sndBack, pixelTex, cyanSoulTex);
        }

        public void Open()
        {
            if (!_assetsLoaded)
            {
                BuildSpriteGallery();
                LoadAllTracks();
                _assetsLoaded = true;
            }

            _mode = DirMode.Root;
            _inputBuffer = string.Empty;
            _activeSprite = null;
            _activeTrack = null;
            _isTrackPaused = false;
            _isScrubbingTimeline = false;
            _highlightedTrack = _tracks.Count > 0 ? 0 : -1;
            _musicScrollOffset = 0;
            _inputCooldown = 0.18f;

            PrintRootGreeting();
        }

        public void OnTextInput(char ch)
        {
            if (ch == '\b')
            {
                if (_inputBuffer.Length > 0)
                {
                    _inputBuffer = _inputBuffer.Substring(0, _inputBuffer.Length - 1);
                    PlayClip(_sndKeyBlip);
                }
                return;
            }

            if (ch == '\r' || ch == '\n')
            {
                return;
            }

            if (!char.IsControl(ch) && _inputBuffer.Length < 40)
            {
                _inputBuffer += ch;
                PlayClip(_sndKeyBlip);
            }
        }

        public bool HandleInput(float dt, Action<AudioClip> playSfx, float bgmVolume, Action resumeTitleBgm)
        {
            _lastBgmVolume = bgmVolume;

            // Advance fax-machine top-to-bottom scanline load
            if (_activeSprite != null && _faxProgress < 1f)
            {
                _faxProgress = Mathf.Min(1f, _faxProgress + dt / FaxLoadDuration);
                _faxBlipTimer += dt;
                if (_faxBlipTimer >= 0.085f && _faxProgress < 1f)
                {
                    _faxBlipTimer = 0f;
                    playSfx?.Invoke(_sndKeyBlip);
                }
            }

            // Advance sprite animation once fax load finishes
            if (_activeSprite != null && _faxProgress >= 1f && _isPlayingAnim)
            {
                AdvanceAnimation(dt);
            }

            if (_inputCooldown > 0f)
            {
                _inputCooldown -= dt;
                return false;
            }

            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                return false;
            }

            // ESC exits current view or leaves Backstage
            if (kb.escapeKey.wasPressedThisFrame)
            {
                if (_activeSprite != null)
                {
                    _activeSprite = null;
                    _isPlayingAnim = false;
                    playSfx?.Invoke(_sndBack);
                    _inputCooldown = 0.14f;
                    return false;
                }
                if (_mode != DirMode.Root)
                {
                    StopCustomAudio(resumeTitleBgm);
                    _mode = DirMode.Root;
                    _inputBuffer = string.Empty;
                    PrintRootGreeting();
                    playSfx?.Invoke(_sndBack);
                    _inputCooldown = 0.14f;
                    return false;
                }
                StopCustomAudio(resumeTitleBgm);
                playSfx?.Invoke(_sndBack);
                return true;
            }

            // ENTER executes typed command, or plays highlighted music track if prompt is empty
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                string cmd = _inputBuffer.Trim();
                _inputBuffer = string.Empty;

                if (!string.IsNullOrEmpty(cmd))
                {
                    bool shouldExit = ExecuteCommand(cmd, playSfx, bgmVolume, resumeTitleBgm);
                    _inputCooldown = 0.12f;
                    return shouldExit;
                }

                // Empty ENTER in Music mode: open/play highlighted track or toggle play/pause
                if (_mode == DirMode.Music && _tracks.Count > 0)
                {
                    if (_highlightedTrack >= 0 && _highlightedTrack < _tracks.Count)
                    {
                        TrackEntry target = _tracks[_highlightedTrack];
                        if (_activeTrack == target)
                        {
                            TogglePlayPause(bgmVolume);
                        }
                        else
                        {
                            OpenAndPlayTrack(target, bgmVolume);
                        }
                        playSfx?.Invoke(_sndSelect);
                        _inputCooldown = 0.14f;
                    }
                }
                // Empty ENTER in Sprite viewer: toggle animation
                else if (_mode == DirMode.Sprites && _activeSprite != null && _faxProgress >= 1f)
                {
                    ToggleSpriteAnimation(playSfx);
                    _inputCooldown = 0.14f;
                }
                return false;
            }

            // Arrow navigation when command line is empty
            if (string.IsNullOrEmpty(_inputBuffer))
            {
                if (_mode == DirMode.Sprites && _activeSprite != null)
                {
                    if (kb.leftArrowKey.wasPressedThisFrame && _activeSprite.Clips.Count > 1)
                    {
                        _activeClipIndex = (_activeClipIndex - 1 + _activeSprite.Clips.Count) % _activeSprite.Clips.Count;
                        StartFaxLoad();
                        playSfx?.Invoke(_sndMove);
                        _inputCooldown = 0.12f;
                    }
                    else if (kb.rightArrowKey.wasPressedThisFrame && _activeSprite.Clips.Count > 1)
                    {
                        _activeClipIndex = (_activeClipIndex + 1) % _activeSprite.Clips.Count;
                        StartFaxLoad();
                        playSfx?.Invoke(_sndMove);
                        _inputCooldown = 0.12f;
                    }
                    else if (kb.tabKey.wasPressedThisFrame && _faxProgress >= 1f)
                    {
                        ToggleSpriteAnimation(playSfx);
                        _inputCooldown = 0.14f;
                    }
                }
                else if (_mode == DirMode.Music && _tracks.Count > 0)
                {
                    if (kb.upArrowKey.wasPressedThisFrame)
                    {
                        _highlightedTrack = (_highlightedTrack - 1 + _tracks.Count) % _tracks.Count;
                        EnsureMusicScroll();
                        playSfx?.Invoke(_sndMove);
                        _inputCooldown = 0.1f;
                    }
                    else if (kb.downArrowKey.wasPressedThisFrame)
                    {
                        _highlightedTrack = (_highlightedTrack + 1) % _tracks.Count;
                        EnsureMusicScroll();
                        playSfx?.Invoke(_sndMove);
                        _inputCooldown = 0.1f;
                    }
                    else if (kb.leftArrowKey.wasPressedThisFrame && _activeTrack != null)
                    {
                        SeekRelative(-5f);
                        _inputCooldown = 0.1f;
                    }
                    else if (kb.rightArrowKey.wasPressedThisFrame && _activeTrack != null)
                    {
                        SeekRelative(5f);
                        _inputCooldown = 0.1f;
                    }
                }
            }

            return false;
        }

        private bool ExecuteCommand(string rawCmd, Action<AudioClip> playSfx, float bgmVolume, Action resumeTitleBgm)
        {
            string lower = rawCmd.ToLowerInvariant().Trim();
            LogLine(GetPromptPrefix() + rawCmd);

            if (lower == "exit" || lower == "quit" || lower == "close")
            {
                StopCustomAudio(resumeTitleBgm);
                playSfx?.Invoke(_sndBack);
                return true;
            }

            if (lower == "cls" || lower == "clear")
            {
                _terminalLog.Clear();
                if (_mode == DirMode.Root) PrintRootGreeting();
                else if (_mode == DirMode.Sprites) PrintSpritesDir();
                else if (_mode == DirMode.Music) PrintMusicDir();
                playSfx?.Invoke(_sndKeyBlip);
                return false;
            }

            if (lower == "back" || lower == "cd.." || lower == "cd .." || lower == "..")
            {
                if (_activeSprite != null)
                {
                    _activeSprite = null;
                    _isPlayingAnim = false;
                    PrintSpritesDir();
                    playSfx?.Invoke(_sndBack);
                    return false;
                }
                if (_mode != DirMode.Root)
                {
                    StopCustomAudio(resumeTitleBgm);
                    _mode = DirMode.Root;
                    PrintRootGreeting();
                    playSfx?.Invoke(_sndBack);
                    return false;
                }
                StopCustomAudio(resumeTitleBgm);
                playSfx?.Invoke(_sndBack);
                return true;
            }

            if (lower == "sprites" || lower == "cd sprites" || lower == "dir sprites")
            {
                StopCustomAudio(resumeTitleBgm);
                _mode = DirMode.Sprites;
                _activeSprite = null;
                PrintSpritesDir();
                playSfx?.Invoke(_sndSelect);
                return false;
            }

            if (lower == "music" || lower == "cd music" || lower == "dir music" || lower == "soundtest")
            {
                _mode = DirMode.Music;
                _activeSprite = null;
                if (_bgmSource != null)
                {
                    _bgmSource.Stop();
                }
                _activeTrack = null;
                _isTrackPaused = false;
                PrintMusicDir();
                playSfx?.Invoke(_sndSelect);
                return false;
            }

            if (lower == "dir" || lower == "ls" || lower == "help")
            {
                if (_mode == DirMode.Root) PrintRootGreeting();
                else if (_mode == DirMode.Sprites) PrintSpritesDir();
                else PrintMusicDir();
                playSfx?.Invoke(_sndKeyBlip);
                return false;
            }

            // Sprite lookup (works in Sprites dir or even directly from Root)
            GalleryEntry matchedSprite = FindSpriteByCommand(lower);
            if (matchedSprite != null)
            {
                if (_mode == DirMode.Music)
                {
                    StopCustomAudio(resumeTitleBgm);
                }
                _mode = DirMode.Sprites;
                _activeSprite = matchedSprite;
                _activeClipIndex = 0;
                StartFaxLoad();
                LogLine($"loading {matchedSprite.Key}.img ...");
                playSfx?.Invoke(_sndSelect);
                return false;
            }

            // Animation toggle commands while viewing a sprite
            if (_mode == DirMode.Sprites && _activeSprite != null)
            {
                if (lower == "play" || lower == "anim" || lower == "animate" || lower == "pause" || lower == "stop")
                {
                    ToggleSpriteAnimation(playSfx);
                    return false;
                }
                // Match clip label (e.g. 'fire', 'die', 'idle', 'attack', 'bone', etc.)
                for (int i = 0; i < _activeSprite.Clips.Count; i++)
                {
                    if (_activeSprite.Clips[i].Label.ToLowerInvariant().Contains(lower))
                    {
                        _activeClipIndex = i;
                        StartFaxLoad();
                        playSfx?.Invoke(_sndSelect);
                        return false;
                    }
                }
            }

            // Music track lookup (by number or partial name)
            if (_mode == DirMode.Music)
            {
                TrackEntry matchedTrack = FindTrackByCommand(lower);
                if (matchedTrack != null)
                {
                    _highlightedTrack = _tracks.IndexOf(matchedTrack);
                    EnsureMusicScroll();
                    OpenAndPlayTrack(matchedTrack, bgmVolume);
                    playSfx?.Invoke(_sndSelect);
                    return false;
                }
            }

            LogLine($"bad command or file name: '{rawCmd}'");
            playSfx?.Invoke(_sndBack);
            return false;
        }

        private void PrintRootGreeting()
        {
            _terminalLog.Clear();
            LogLine("welcome to dir C:\\BACKSTAGE\\");
            LogLine("system archive ready. select a subdirectory:");
            LogLine("  sprites");
            LogLine("  music");
            LogLine("type 'sprites' or 'music'  (or 'exit')");
        }

        private void PrintSpritesDir()
        {
            _terminalLog.Clear();
            LogLine("dir C:\\BACKSTAGE\\SPRITES\\");
            LogLine("sprite values:");
            LogLine("  owen");
            LogLine("  enemies (golfer, epic face, illuminati)");
            LogLine("  world props");
            LogLine("  soul");
            LogLine("type a name to load  |  'music'  |  'back'");
        }

        private void PrintMusicDir()
        {
            _terminalLog.Clear();
            LogLine("dir C:\\BACKSTAGE\\MUSIC\\");
            LogLine($"music values ({_tracks.Count} files):");
            LogLine("click a file, press UP/DN + ENTER, or type name/number.");
        }

        private void LogLine(string line)
        {
            _terminalLog.Add(line);
            while (_terminalLog.Count > 14)
            {
                _terminalLog.RemoveAt(0);
            }
        }

        private string GetPromptPrefix()
        {
            return _mode switch
            {
                DirMode.Sprites => "C:\\BACKSTAGE\\SPRITES> ",
                DirMode.Music => "C:\\BACKSTAGE\\MUSIC> ",
                _ => "C:\\BACKSTAGE> "
            };
        }

        public void Draw(Font font)
        {
            if (font != null)
            {
                GUI.skin.font = font;
            }

            // Calm dark CRT background
            GUI.color = new Color(0.02f, 0.022f, 0.026f, 1f);
            GUI.DrawTexture(new Rect(0f, 0f, 640f, 480f), _pixelTex);

            // Keep subtle steady background static (no shakes/flickers)
            DrawSteadyStatic(0.045f);

            // Keep clean thin 2px line stroke outline
            GUI.color = new Color(0.88f, 0.9f, 0.92f, 0.38f);
            GUI.DrawTexture(new Rect(18f, 18f, 604f, 2f), _pixelTex);
            GUI.DrawTexture(new Rect(18f, 460f, 604f, 2f), _pixelTex);
            GUI.DrawTexture(new Rect(18f, 18f, 2f, 444f), _pixelTex);
            GUI.DrawTexture(new Rect(620f, 18f, 2f, 444f), _pixelTex);
            GUI.color = Color.white;

            if (_mode == DirMode.Sprites && _activeSprite != null)
            {
                DrawSpriteTerminalView();
            }
            else if (_mode == DirMode.Music)
            {
                DrawMusicTerminalView();
            }
            else
            {
                DrawPlainTerminalLog();
            }

            // Always-visible DOS command prompt at bottom
            DrawCommandPrompt();
        }

        private void DrawPlainTerminalLog()
        {
            GUIStyle cmdStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = true,
                normal = { textColor = new Color(0.88f, 0.9f, 0.92f, 0.96f) }
            };
            GUIStyle outStyle = new GUIStyle(cmdStyle)
            {
                normal = { textColor = new Color(0.68f, 0.72f, 0.75f, 0.92f) }
            };

            float y = 44f;
            float lineH = 24f;
            for (int i = 0; i < _terminalLog.Count; i++)
            {
                string line = _terminalLog[i];
                bool isPromptLine = line.StartsWith("C:\\") || line.StartsWith("welcome") || line.StartsWith("dir ");
                GUI.Label(new Rect(38f, y + i * lineH, 564f, 24f), line, isPromptLine ? cmdStyle : outStyle);
            }
        }

        private void DrawSpriteTerminalView()
        {
            GUIStyle headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = false,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = new Color(0.88f, 0.9f, 0.92f) }
            };
            GUIStyle mutedStyle = new GUIStyle(headerStyle)
            {
                fontSize = 11,
                wordWrap = false,
                normal = { textColor = new Color(0.64f, 0.68f, 0.72f) }
            };

            SpriteClip clip = GetActiveClip();
            char spin = SpinnerFrames[(int)(Time.unscaledTime * 10f) % SpinnerFrames.Length];
            string variantShort = clip != null ? clip.Label.ToLowerInvariant() : "";
            string countSuffix = _activeSprite.Clips.Count > 1 ? $" ({_activeClipIndex + 1}/{_activeSprite.Clips.Count})" : "";
            string headerText = _faxProgress < 1f
                ? $"C:\\BACKSTAGE\\SPRITES\\{_activeSprite.Key.ToUpperInvariant()}   [{spin} PULLING DATA {Mathf.RoundToInt(_faxProgress * 100f)}%]"
                : $"C:\\BACKSTAGE\\SPRITES\\{_activeSprite.Key.ToUpperInvariant()}   //   {variantShort}{countSuffix}";

            GUI.Label(new Rect(36f, 32f, 568f, 20f), headerText, headerStyle);

            // Thin-outlined CRT image frame
            Rect frame = new Rect(36f, 58f, 568f, 224f);
            GUI.color = new Color(0.01f, 0.012f, 0.015f, 0.92f);
            GUI.DrawTexture(frame, _pixelTex);
            DrawThinOutline(frame, new Color(0.88f, 0.9f, 0.92f, 0.3f));
            GUI.color = Color.white;

            if (clip != null)
            {
                Rect inner = new Rect(frame.x + 24f, frame.y + 10f, frame.width - 48f, frame.height - 46f);
                DrawSpriteClipFaxReveal(clip, inner, _faxProgress);

                // Bottom bar inside image frame: DOS progress bar while pulling data, else clean single-line controls
                float ctrlY = frame.y + frame.height - 28f;
                if (_faxProgress < 1f)
                {
                    DrawDosLoadingBar(new Rect(frame.x + 16f, ctrlY, frame.width - 32f, 22f), _faxProgress, spin);
                }
                else
                {
                    if (_activeSprite.Clips.Count > 1)
                    {
                        Rect prevBtn = new Rect(frame.x + 12f, ctrlY, 82f, 22f);
                        Rect nextBtn = new Rect(frame.x + frame.width - 94f, ctrlY, 82f, 22f);
                        if (DrawTerminalButton(prevBtn, "< PREV"))
                        {
                            _activeClipIndex = (_activeClipIndex - 1 + _activeSprite.Clips.Count) % _activeSprite.Clips.Count;
                            StartFaxLoad();
                            PlayClip(_sndMove);
                        }
                        if (DrawTerminalButton(nextBtn, "NEXT >"))
                        {
                            _activeClipIndex = (_activeClipIndex + 1) % _activeSprite.Clips.Count;
                            StartFaxLoad();
                            PlayClip(_sndMove);
                        }
                    }

                    if (clip.IsAnimatable)
                    {
                        Rect animBtn = new Rect(frame.x + frame.width * 0.5f - 108f, ctrlY, 216f, 22f);
                        string animText = _isPlayingAnim
                            ? $"[ PAUSE ANIM ({_currentFrame + 1}/{clip.TotalFrames}) ]"
                            : "[ PLAY ANIMATION ]";
                        if (DrawTerminalButton(animBtn, animText))
                        {
                            ToggleSpriteAnimation(PlayClip);
                        }
                    }
                    else
                    {
                        GUIStyle centerMuted = new GUIStyle(mutedStyle) { alignment = TextAnchor.MiddleCenter };
                        GUI.Label(new Rect(frame.x + 102f, ctrlY, frame.width - 204f, 22f), $"{variantShort}{countSuffix}", centerMuted);
                    }
                }
            }

            // Lowkey terminal description block
            Rect descRect = new Rect(36f, 294f, 568f, 108f);
            GUI.color = new Color(0.015f, 0.017f, 0.02f, 0.9f);
            GUI.DrawTexture(descRect, _pixelTex);
            DrawThinOutline(descRect, new Color(0.88f, 0.9f, 0.92f, 0.28f));
            GUI.color = Color.white;

            GUIStyle descStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                normal = { textColor = new Color(0.84f, 0.87f, 0.9f) }
            };
            GUI.Label(new Rect(descRect.x + 12f, descRect.y + 10f, descRect.width - 24f, descRect.height - 16f), _activeSprite.Description, descStyle);
        }

        private void DrawMusicTerminalView()
        {
            GUIStyle headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = new Color(0.88f, 0.9f, 0.92f) }
            };
            GUIStyle mutedStyle = new GUIStyle(headerStyle)
            {
                fontSize = 11,
                normal = { textColor = new Color(0.62f, 0.66f, 0.7f) }
            };

            GUI.Label(new Rect(36f, 30f, 568f, 20f), $"dir C:\\BACKSTAGE\\MUSIC\\   ({_tracks.Count} audio files)", headerStyle);
            GUI.Label(new Rect(36f, 49f, 568f, 18f), "click a file, use UP/DN + ENTER, or type a track name/number below.", mutedStyle);

            // File list frame
            Rect listBox = new Rect(36f, 72f, 568f, 176f);
            GUI.color = new Color(0.012f, 0.014f, 0.018f, 0.92f);
            GUI.DrawTexture(listBox, _pixelTex);
            DrawThinOutline(listBox, new Color(0.88f, 0.9f, 0.92f, 0.3f));
            GUI.color = Color.white;

            GUIStyle rowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false
            };
            GUIStyle catStyle = new GUIStyle(rowStyle)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleRight
            };

            float rowH = 26f;
            int endIdx = Mathf.Min(_tracks.Count, _musicScrollOffset + MusicVisibleRows);
            Event ev = Event.current;

            for (int i = _musicScrollOffset; i < endIdx; i++)
            {
                int row = i - _musicScrollOffset;
                Rect rowRect = new Rect(listBox.x + 8f, listBox.y + 8f + row * rowH, listBox.width - 16f, rowH - 2f);
                bool isHighlighted = i == _highlightedTrack;
                bool isActive = _activeTrack == _tracks[i];

                if (isHighlighted)
                {
                    GUI.color = new Color(0.88f, 0.9f, 0.92f, 0.14f);
                    GUI.DrawTexture(rowRect, _pixelTex);
                    GUI.color = Color.white;
                }

                // Mouse click selects & opens track
                if (ev.type == EventType.MouseDown && ev.button == 0 && rowRect.Contains(ev.mousePosition))
                {
                    _highlightedTrack = i;
                    if (_activeTrack == _tracks[i])
                    {
                        TogglePlayPause(_lastBgmVolume);
                    }
                    else
                    {
                        OpenAndPlayTrack(_tracks[i], _lastBgmVolume);
                    }
                    PlayClip(_sndSelect);
                    ev.Use();
                }

                rowStyle.normal.textColor = isActive
                    ? new Color(0.95f, 0.98f, 1f)
                    : (isHighlighted ? new Color(0.9f, 0.92f, 0.95f) : new Color(0.68f, 0.72f, 0.75f));
                catStyle.normal.textColor = new Color(0.55f, 0.6f, 0.65f);

                string prefix = isActive ? "> " : (isHighlighted ? "- " : "  ");
                GUI.Label(new Rect(rowRect.x + 6f, rowRect.y, rowRect.width - 90f, rowRect.height), $"{prefix}{i + 1:00}. {_tracks[i].DisplayName}", rowStyle);
                GUI.Label(new Rect(rowRect.x + rowRect.width - 84f, rowRect.y, 78f, rowRect.height), $"[{_tracks[i].Category}]", catStyle);
            }

            // Mouse wheel scrolling on list
            if (ev.type == EventType.ScrollWheel && listBox.Contains(ev.mousePosition) && _tracks.Count > MusicVisibleRows)
            {
                int delta = ev.delta.y > 0f ? 1 : -1;
                _musicScrollOffset = Mathf.Clamp(_musicScrollOffset + delta, 0, Mathf.Max(0, _tracks.Count - MusicVisibleRows));
                ev.Use();
            }

            // Retro Audio File Player panel (with clickable Play/Pause, Stop, and mouse-scrubbable seek bar)
            Rect playerBox = new Rect(36f, 260f, 568f, 142f);
            GUI.color = new Color(0.014f, 0.016f, 0.02f, 0.94f);
            GUI.DrawTexture(playerBox, _pixelTex);
            DrawThinOutline(playerBox, new Color(0.88f, 0.9f, 0.92f, 0.35f));
            GUI.color = Color.white;

            if (_activeTrack == null)
            {
                GUIStyle emptyStyle = new GUIStyle(mutedStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 12 };
                GUI.Label(playerBox, "no audio file loaded  —  click a track above or press ENTER", emptyStyle);
                return;
            }

            float length = Mathf.Max(0.01f, _activeTrack.Clip.length);
            float curTime = (_bgmSource != null && _bgmSource.clip == _activeTrack.Clip) ? Mathf.Clamp(_bgmSource.time, 0f, length) : 0f;
            float pct = Mathf.Clamp01(curTime / length);
            bool isPlaying = _bgmSource != null && _bgmSource.isPlaying;

            string stateStr = isPlaying ? "PLAYING" : (_isTrackPaused ? "PAUSED" : "STOPPED");
            GUI.Label(new Rect(playerBox.x + 14f, playerBox.y + 12f, playerBox.width - 140f, 22f), $"FILE: {_activeTrack.DisplayName}", headerStyle);
            GUIStyle stateStyle = new GUIStyle(mutedStyle) { alignment = TextAnchor.MiddleRight };
            GUI.Label(new Rect(playerBox.x + playerBox.width - 124f, playerBox.y + 12f, 110f, 22f), $"[{stateStr}]", stateStyle);

            // Scrubbable timeline bar
            Rect barHitRect = new Rect(playerBox.x + 14f, playerBox.y + 48f, playerBox.width - 28f, 24f);
            Rect barTrack = new Rect(barHitRect.x, barHitRect.y + 8f, barHitRect.width, 8f);

            // Handle mouse click / drag seeking
            if (ev.type == EventType.MouseDown && ev.button == 0 && barHitRect.Contains(ev.mousePosition))
            {
                _isScrubbingTimeline = true;
                SeekToNormalized(Mathf.InverseLerp(barTrack.x, barTrack.x + barTrack.width, ev.mousePosition.x));
                ev.Use();
            }
            else if (ev.type == EventType.MouseDrag && _isScrubbingTimeline)
            {
                SeekToNormalized(Mathf.InverseLerp(barTrack.x, barTrack.x + barTrack.width, ev.mousePosition.x));
                ev.Use();
            }
            else if (ev.type == EventType.MouseUp && _isScrubbingTimeline)
            {
                _isScrubbingTimeline = false;
                ev.Use();
            }

            // Draw retro track & playhead
            GUI.color = new Color(0.88f, 0.9f, 0.92f, 0.22f);
            GUI.DrawTexture(barTrack, _pixelTex);
            GUI.color = new Color(0.88f, 0.9f, 0.92f, 0.85f);
            GUI.DrawTexture(new Rect(barTrack.x, barTrack.y, barTrack.width * pct, barTrack.height), _pixelTex);
            float headX = barTrack.x + barTrack.width * pct - 3f;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(headX, barTrack.y - 4f, 6f, 16f), _pixelTex);

            // Timecode readout
            GUI.Label(new Rect(playerBox.x + 14f, playerBox.y + 76f, 220f, 20f), $"{FormatTime(curTime)} / {FormatTime(length)}", mutedStyle);
            GUIStyle scrubHint = new GUIStyle(mutedStyle) { alignment = TextAnchor.MiddleRight };
            GUI.Label(new Rect(playerBox.x + playerBox.width - 260f, playerBox.y + 76f, 246f, 20f), "click/drag bar or LEFT/RIGHT to seek", scrubHint);

            // Retro buttons: [ PLAY / PAUSE ]  [ STOP ]  [ -5s ]  [ +5s ]
            float btnY = playerBox.y + 104f;
            if (DrawTerminalButton(new Rect(playerBox.x + 14f, btnY, 120f, 24f), isPlaying ? "[ PAUSE ]" : "[ PLAY ]"))
            {
                TogglePlayPause(_lastBgmVolume);
                PlayClip(_sndSelect);
            }
            if (DrawTerminalButton(new Rect(playerBox.x + 144f, btnY, 84f, 24f), "[ STOP ]"))
            {
                if (_bgmSource != null)
                {
                    _bgmSource.Stop();
                    _bgmSource.time = 0f;
                }
                _isTrackPaused = false;
                PlayClip(_sndBack);
            }
            if (DrawTerminalButton(new Rect(playerBox.x + 238f, btnY, 72f, 24f), "[ -5s ]"))
            {
                SeekRelative(-5f);
            }
            if (DrawTerminalButton(new Rect(playerBox.x + 318f, btnY, 72f, 24f), "[ +5s ]"))
            {
                SeekRelative(5f);
            }
        }

        private void DrawCommandPrompt()
        {
            // Divider line above prompt
            GUI.color = new Color(0.88f, 0.9f, 0.92f, 0.28f);
            GUI.DrawTexture(new Rect(28f, 412f, 584f, 1f), _pixelTex);
            GUI.color = Color.white;

            bool cursorOn = Mathf.FloorToInt(Time.unscaledTime * 3.5f) % 2 == 0;
            string cursor = cursorOn ? "_" : "";

            GUIStyle promptStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                normal = { textColor = new Color(0.92f, 0.94f, 0.96f) }
            };
            GUI.Label(new Rect(36f, 420f, 568f, 24f), GetPromptPrefix() + _inputBuffer + cursor, promptStyle);

            GUIStyle microHint = new GUIStyle(GUI.skin.label)
            {
                fontSize = 10,
                wordWrap = false,
                alignment = TextAnchor.MiddleRight,
                normal = { textColor = new Color(0.5f, 0.54f, 0.58f) }
            };
            GUI.Label(new Rect(40f, 440f, 540f, 16f), "type command + ENTER  |  ESC: back", microHint);
        }

        private void DrawDosLoadingBar(Rect rect, float progress, char spin)
        {
            float p = Mathf.Clamp01(progress);
            int totalBlocks = 18;
            int filledBlocks = Mathf.RoundToInt(p * totalBlocks);

            // Left label with ASCII spinner
            GUIStyle lblStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                wordWrap = false,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = new Color(0.78f, 0.82f, 0.86f) }
            };
            int sector = Mathf.Clamp(Mathf.CeilToInt(p * 8f), 1, 8);
            GUI.Label(new Rect(rect.x, rect.y, 185f, rect.height), $"[{spin}] READING SEC 0{sector}/08", lblStyle);

            // Segmented retro block progress bar
            float barX = rect.x + 190f;
            float barW = 216f;
            float segGap = 2f;
            float segW = (barW - segGap * (totalBlocks - 1)) / totalBlocks;
            DrawThinOutline(new Rect(barX - 4f, rect.y + 3f, barW + 8f, rect.height - 6f), new Color(0.88f, 0.9f, 0.92f, 0.4f));
            for (int i = 0; i < totalBlocks; i++)
            {
                GUI.color = i < filledBlocks
                    ? new Color(0.88f, 0.9f, 0.92f, 0.88f)
                    : new Color(0.88f, 0.9f, 0.92f, 0.12f);
                GUI.DrawTexture(new Rect(barX + i * (segW + segGap), rect.y + 6f, segW, rect.height - 12f), _pixelTex);
            }
            GUI.color = Color.white;

            // Right percentage + baud speed
            GUIStyle pctStyle = new GUIStyle(lblStyle) { alignment = TextAnchor.MiddleRight };
            GUI.Label(new Rect(barX + barW + 10f, rect.y, rect.width - (barX - rect.x) - barW - 10f, rect.height), $"{Mathf.RoundToInt(p * 100f):00}%  14.4k", pctStyle);
        }

        private bool DrawTerminalButton(Rect rect, string label)
        {
            Event ev = Event.current;
            bool hover = rect.Contains(ev.mousePosition);
            GUI.color = hover ? new Color(0.88f, 0.9f, 0.92f, 0.18f) : new Color(0.02f, 0.024f, 0.03f, 0.9f);
            GUI.DrawTexture(rect, _pixelTex);
            DrawThinOutline(rect, new Color(0.88f, 0.9f, 0.92f, hover ? 0.75f : 0.35f));
            GUI.color = Color.white;

            GUIStyle style = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                wordWrap = false,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = hover ? Color.white : new Color(0.8f, 0.84f, 0.88f) }
            };
            GUI.Label(rect, label, style);

            if (ev.type == EventType.MouseDown && ev.button == 0 && hover)
            {
                ev.Use();
                return true;
            }
            return false;
        }

        private void DrawSpriteClipFaxReveal(SpriteClip clip, Rect bounds, float progress)
        {
            if (progress <= 0.001f)
            {
                return;
            }

            // Quantize progress to crisp fax scanlines (2px steps)
            float clamped = Mathf.Clamp01(progress);

            if (clip.StripTexture != null)
            {
                int count = Mathf.Max(1, clip.StripFrameCount);
                int frame = Mathf.Clamp(_currentFrame, 0, count - 1);
                float frameW = (float)clip.StripTexture.width / count;
                float frameH = clip.StripTexture.height;
                Rect fullDst = FitAspect(bounds, frameW, frameH);
                float revealH = Mathf.Max(1f, Mathf.Floor(fullDst.height * clamped));
                float frac = revealH / Mathf.Max(1f, fullDst.height);

                Rect drawDst = new Rect(fullDst.x, fullDst.y, fullDst.width, revealH);
                // In Unity GUI TexCoords, V=1 is top of image, V=0 is bottom
                Rect uv = new Rect((float)frame / count, 1f - frac, 1f / count, frac);
                GUI.DrawTextureWithTexCoords(drawDst, clip.StripTexture, uv, true);

                if (clamped < 1f)
                {
                    GUI.color = new Color(0.9f, 0.95f, 1f, 0.75f);
                    GUI.DrawTexture(new Rect(fullDst.x - 4f, fullDst.y + revealH, fullDst.width + 8f, 2f), _pixelTex);
                    GUI.color = Color.white;
                }
                return;
            }

            if (clip.FrameTextures != null && clip.FrameTextures.Length > 0)
            {
                int frame = Mathf.Clamp(_currentFrame, 0, clip.FrameTextures.Length - 1);
                Texture2D tex = clip.FrameTextures[frame];
                if (tex != null)
                {
                    Rect cropUv = GetTightUvRect(tex);
                    float cropW = tex.width * cropUv.width;
                    float cropH = tex.height * cropUv.height;
                    Rect fullDst = FitAspect(bounds, cropW, cropH);
                    float revealH = Mathf.Max(1f, Mathf.Floor(fullDst.height * clamped));
                    float frac = revealH / Mathf.Max(1f, fullDst.height);

                    Rect drawDst = new Rect(fullDst.x, fullDst.y, fullDst.width, revealH);
                    float uvH = cropUv.height * frac;
                    Rect uv = new Rect(cropUv.x, cropUv.yMax - uvH, cropUv.width, uvH);
                    GUI.DrawTextureWithTexCoords(drawDst, tex, uv, true);

                    if (clamped < 1f)
                    {
                        GUI.color = new Color(0.9f, 0.95f, 1f, 0.75f);
                        GUI.DrawTexture(new Rect(fullDst.x - 4f, fullDst.y + revealH, fullDst.width + 8f, 2f), _pixelTex);
                        GUI.color = Color.white;
                    }
                }
            }
        }

        /// <summary>
        /// Computes and caches the tight non-transparent UV rect for any texture (even when Read/Write is disabled)
        /// so padded sprites like Golfer and World Props scale crisply to fill the preview stage.
        /// </summary>
        private Rect GetTightUvRect(Texture2D tex)
        {
            if (tex == null)
            {
                return new Rect(0f, 0f, 1f, 1f);
            }
            if (_tightUvCache.TryGetValue(tex, out Rect cached))
            {
                return cached;
            }

            Rect result = new Rect(0f, 0f, 1f, 1f);
            RenderTexture prev = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                Texture2D readable = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                readable.ReadPixels(new Rect(0f, 0f, tex.width, tex.height), 0, 0);
                readable.Apply();

                Color32[] pixels = readable.GetPixels32();
                int w = tex.width;
                int h = tex.height;
                int minX = w, minY = h, maxX = -1, maxY = -1;

                for (int y = 0; y < h; y++)
                {
                    int rowOffset = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (pixels[rowOffset + x].a > 12)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }

                UnityEngine.Object.Destroy(readable);

                if (maxX >= minX && maxY >= minY)
                {
                    int padX = Mathf.Max(2, Mathf.RoundToInt((maxX - minX + 1) * 0.05f));
                    int padY = Mathf.Max(2, Mathf.RoundToInt((maxY - minY + 1) * 0.05f));
                    minX = Mathf.Max(0, minX - padX);
                    minY = Mathf.Max(0, minY - padY);
                    maxX = Mathf.Min(w - 1, maxX + padX);
                    maxY = Mathf.Min(h - 1, maxY + padY);
                    result = new Rect(
                        (float)minX / w,
                        (float)minY / h,
                        (float)(maxX - minX + 1) / w,
                        (float)(maxY - minY + 1) / h);
                }
            }
            catch
            {
                result = new Rect(0f, 0f, 1f, 1f);
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }

            _tightUvCache[tex] = result;
            return result;
        }

        private void DrawSteadyStatic(float alpha)
        {
            if (_staticFrames != null && _staticFrames.Length > 0)
            {
                int idx = (int)(Time.unscaledTime * 18f) % _staticFrames.Length;
                Texture2D tex = _staticFrames[idx];
                if (tex != null)
                {
                    GUI.color = new Color(1f, 1f, 1f, alpha);
                    GUI.DrawTexture(new Rect(0f, 0f, 640f, 480f), tex, ScaleMode.StretchToFill);
                    GUI.color = Color.white;
                }
            }
        }

        private void DrawThinOutline(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1f), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y + rect.height - 1f, rect.width, 1f), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y, 1f, rect.height), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x + rect.width - 1f, rect.y, 1f, rect.height), _pixelTex);
            GUI.color = Color.white;
        }

        private void StartFaxLoad()
        {
            _faxProgress = 0f;
            _faxBlipTimer = 0f;
            _isPlayingAnim = false;
            _animTimer = 0f;
            _currentFrame = 0;
        }

        private void ToggleSpriteAnimation(Action<AudioClip> playSfx)
        {
            SpriteClip clip = GetActiveClip();
            if (clip == null || !clip.IsAnimatable)
            {
                return;
            }
            _isPlayingAnim = !_isPlayingAnim;
            if (!_isPlayingAnim)
            {
                _currentFrame = 0;
                _animTimer = 0f;
            }
            playSfx?.Invoke(_sndSelect);
        }

        private SpriteClip GetActiveClip()
        {
            if (_activeSprite == null || _activeSprite.Clips.Count == 0)
            {
                return null;
            }
            return _activeSprite.Clips[Mathf.Clamp(_activeClipIndex, 0, _activeSprite.Clips.Count - 1)];
        }

        private void AdvanceAnimation(float dt)
        {
            SpriteClip clip = GetActiveClip();
            if (clip == null || !clip.IsAnimatable)
            {
                _isPlayingAnim = false;
                return;
            }
            float frameDur = 1f / Mathf.Max(1f, clip.Fps);
            _animTimer += dt;
            if (_animTimer >= frameDur)
            {
                _animTimer -= frameDur;
                _currentFrame = (_currentFrame + 1) % clip.TotalFrames;
            }
        }

        private GalleryEntry FindSpriteByCommand(string lower)
        {
            foreach (GalleryEntry e in _entries)
            {
                if (e.Key == lower || e.DisplayName.ToLowerInvariant() == lower)
                {
                    return e;
                }
                if (e.Aliases != null)
                {
                    foreach (string alias in e.Aliases)
                    {
                        if (alias == lower)
                        {
                            return e;
                        }
                    }
                }
            }
            return null;
        }

        private TrackEntry FindTrackByCommand(string lower)
        {
            if (int.TryParse(lower, out int num) && num >= 1 && num <= _tracks.Count)
            {
                return _tracks[num - 1];
            }
            foreach (TrackEntry t in _tracks)
            {
                if (t.DisplayName.ToLowerInvariant() == lower)
                {
                    return t;
                }
            }
            foreach (TrackEntry t in _tracks)
            {
                if (t.DisplayName.ToLowerInvariant().Contains(lower))
                {
                    return t;
                }
            }
            return null;
        }

        private void OpenAndPlayTrack(TrackEntry track, float bgmVolume)
        {
            if (_bgmSource == null || track == null || track.Clip == null)
            {
                return;
            }
            _activeTrack = track;
            _isTrackPaused = false;
            _bgmSource.Stop();
            _bgmSource.clip = track.Clip;
            _bgmSource.time = 0f;
            _bgmSource.volume = bgmVolume;
            _bgmSource.loop = track.Category != "SFX" && track.Category != "VOICE";
            _bgmSource.Play();
        }

        private void TogglePlayPause(float bgmVolume)
        {
            if (_bgmSource == null || _activeTrack == null || _activeTrack.Clip == null)
            {
                return;
            }
            if (_bgmSource.isPlaying)
            {
                _bgmSource.Pause();
                _isTrackPaused = true;
            }
            else if (_isTrackPaused)
            {
                _bgmSource.UnPause();
                _isTrackPaused = false;
            }
            else
            {
                OpenAndPlayTrack(_activeTrack, bgmVolume);
            }
        }

        private void SeekToNormalized(float normalized)
        {
            if (_bgmSource == null || _activeTrack == null || _activeTrack.Clip == null)
            {
                return;
            }
            float clamped = Mathf.Clamp(normalized, 0f, 0.995f);
            float targetTime = clamped * _activeTrack.Clip.length;
            if (_bgmSource.clip != _activeTrack.Clip)
            {
                _bgmSource.clip = _activeTrack.Clip;
            }
            _bgmSource.time = targetTime;
            if (!_bgmSource.isPlaying && !_isTrackPaused)
            {
                _bgmSource.volume = _lastBgmVolume;
                _bgmSource.Play();
            }
        }

        private void SeekRelative(float deltaSeconds)
        {
            if (_bgmSource == null || _activeTrack == null || _activeTrack.Clip == null)
            {
                return;
            }
            float target = Mathf.Clamp(_bgmSource.time + deltaSeconds, 0f, Mathf.Max(0f, _activeTrack.Clip.length - 0.05f));
            _bgmSource.time = target;
        }

        private void StopCustomAudio(Action resumeTitleBgm)
        {
            if (_activeTrack != null && _bgmSource != null)
            {
                _bgmSource.Stop();
                _activeTrack = null;
                _isTrackPaused = false;
                resumeTitleBgm?.Invoke();
            }
        }

        private void EnsureMusicScroll()
        {
            if (_highlightedTrack < _musicScrollOffset)
            {
                _musicScrollOffset = _highlightedTrack;
            }
            else if (_highlightedTrack >= _musicScrollOffset + MusicVisibleRows)
            {
                _musicScrollOffset = _highlightedTrack - MusicVisibleRows + 1;
            }
        }

        private void PlayClip(AudioClip clip)
        {
            if (clip != null && _bgmSource != null)
            {
                _bgmSource.PlayOneShot(clip, 0.35f);
            }
        }

        private static Rect FitAspect(Rect bounds, float srcW, float srcH)
        {
            if (srcW <= 0f || srcH <= 0f)
            {
                return bounds;
            }
            float scale = Mathf.Min(bounds.width / srcW, bounds.height / srcH);
            float w = srcW * scale;
            float h = srcH * scale;
            return new Rect(bounds.x + (bounds.width - w) * 0.5f, bounds.y + (bounds.height - h) * 0.5f, w, h);
        }

        private static string FormatTime(float seconds)
        {
            if (seconds < 0f) seconds = 0f;
            int mins = Mathf.FloorToInt(seconds / 60f);
            int secs = Mathf.FloorToInt(seconds % 60f);
            return $"{mins}:{secs:00}";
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
                bool aVoice = a.name.StartsWith("snd_txt", StringComparison.OrdinalIgnoreCase);
                bool bVoice = b.name.StartsWith("snd_txt", StringComparison.OrdinalIgnoreCase);
                return (aVoice != bVoice)
                    ? (aVoice ? 1 : -1)
                    : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
            });
            foreach (AudioClip clip in clips)
            {
                if (clip != null)
                {
                    _tracks.Add(new TrackEntry
                    {
                        DisplayName = clip.name,
                        Category = CategorizeClip(clip.name),
                        Clip = clip
                    });
                }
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

        private void BuildSpriteGallery()
        {
            _entries.Clear();

            GalleryEntry owen = new GalleryEntry
            {
                Key = "owen",
                DisplayName = "Owen",
                Aliases = new[] { "owen", "portrait", "main" },
                Description = "Owen's old sprites. Looked a little toooo much like Kris from Deltarune to me. (shoutout toby fox). Being redone. This is our main man."
            };
            AddFramesClip(owen, "Overworld Idle", 2f,
                "Sprites/Owen/Owen_Idle_Down_0",
                "Sprites/Owen/Owen_Idle_Side_0",
                "Sprites/Owen/Owen_Idle_Left_0",
                "Sprites/Owen/Owen_Idle_Up_0");
            AddFramesClip(owen, "Walk Down", 7f,
                "Sprites/Owen/Owen_Walk_Down_0",
                "Sprites/Owen/Owen_Walk_Down_1",
                "Sprites/Owen/Owen_Walk_Down_2",
                "Sprites/Owen/Owen_Walk_Down_3");
            AddFramesClip(owen, "Battle Idle", 6f,
                "Sprites/Owen/Battle/Owen_Battle_Idle_0",
                "Sprites/Owen/Battle/Owen_Battle_Idle_1",
                "Sprites/Owen/Battle/Owen_Battle_Idle_2",
                "Sprites/Owen/Battle/Owen_Battle_Idle_3");
            AddFramesClip(owen, "Battle Attack", 8f,
                "Sprites/Owen/Battle/Owen_Battle_Attack_0",
                "Sprites/Owen/Battle/Owen_Battle_Attack_1",
                "Sprites/Owen/Battle/Owen_Battle_Attack_2",
                "Sprites/Owen/Battle/Owen_Battle_Attack_3",
                "Sprites/Owen/Battle/Owen_Battle_Attack_4");
            AddFramesClip(owen, "Battle Defend", 6f,
                "Sprites/Owen/Battle/Owen_Battle_Defend_0",
                "Sprites/Owen/Battle/Owen_Battle_Defend_1",
                "Sprites/Owen/Battle/Owen_Battle_Defend_2");
            AddFramesClip(owen, "Battle Hurt / Downed", 2f,
                "Sprites/Owen/Battle/Owen_Battle_Hurt_0",
                "Sprites/Owen/Battle/Owen_Battle_Downed_Kneel_0",
                "Sprites/Owen/Battle/Owen_Battle_Downed_Flat_0");
            AddSingleClip(owen, "Battle Portrait", "Sprites/Combat/Owen_Battle_Portrait");
            _entries.Add(owen);

            GalleryEntry golfer = new GalleryEntry
            {
                Key = "golfer",
                DisplayName = "Golfer",
                Aliases = new[] { "golfer", "the golfer", "golf" },
                Description = "The Golfer. We were trying to find a way to add a basic first enemy to the game, and Tyler came up with this idea. Not much, but he works, I suppose."
            };
            AddSingleClip(golfer, "Main Sprite", "Sprites/Golfer/Golfer_256");
            AddSingleClip(golfer, "Facing Right (Shadow Eyes)", "Sprites/Golfer/Golfer_Frame_0");
            AddSingleClip(golfer, "Facing Left (Shadow Eyes)", "Sprites/Golfer/Golfer_Frame_3");
            AddSingleClip(golfer, "Hurt / Slashed", "Sprites/Golfer/Golfer_Frame_1");
            AddSingleClip(golfer, "Smiling (Calm Shadow)", "Sprites/Golfer/Golfer_Frame_2");
            AddSingleClip(golfer, "Purified (No Shadow)", "Sprites/Golfer/Golfer_Frame_4");
            _entries.Add(golfer);

            GalleryEntry epicFace = new GalleryEntry
            {
                Key = "epic face",
                DisplayName = "Epic Face",
                Aliases = new[] { "epic face", "epicface", "epic" },
                Description = "The Epic Face. Once a highlight of old internet memes, now a rotted, amalgamized hunk of scrap, reduced to nothing. Not even a shell of its former glory remains."
            };
            AddStripClip(epicFace, "Idle Animation", "Sprites/Enemies/EpicFace/EpicFaceIdle", 14, 10f);
            _entries.Add(epicFace);

            GalleryEntry illuminati = new GalleryEntry
            {
                Key = "illuminati",
                DisplayName = "Illuminati",
                Aliases = new[] { "illuminati", "triangle" },
                Description = "The Illuminati. Shrouded in its prime with both conspiracy and shitposting, this once revered image is now lost most of its original color, attacking any data that moves."
            };
            AddStripClip(illuminati, "Idle", "Sprites/Enemies/Illuminati/Illuminati", 16, 10f);
            AddStripClip(illuminati, "Fire Attack", "Sprites/Enemies/Illuminati/IlluminatiFIRE", 8, 10f);
            AddStripClip(illuminati, "Defeated", "Sprites/Enemies/Illuminati/IlluminatiDIE", 26, 12f);
            _entries.Add(illuminati);

            GalleryEntry props = new GalleryEntry
            {
                Key = "world props",
                DisplayName = "World Props",
                Aliases = new[] { "world props", "world", "props", "world sprites", "bone", "brokentv", "fire barrel", "radio", "salesign", "stopsign", "trashcan", "trashlump", "water bucket" },
                Description = "World sprites. Funny that you'd find these in the digital world, but.. don't ask many questions."
            };
            AddSingleClip(props, "Bone", "Sprites/World/Props/bone");
            AddSingleClip(props, "Broken TV", "Sprites/World/Props/brokentv");
            AddSingleClip(props, "Fire Barrel", "Sprites/World/Props/fire barrel");
            AddSingleClip(props, "Radio", "Sprites/World/Props/redio");
            AddSingleClip(props, "Sale Sign", "Sprites/World/Props/salesign");
            AddSingleClip(props, "Stop Sign", "Sprites/World/Props/stopsign");
            AddSingleClip(props, "Trash Can", "Sprites/World/Props/trashcan");
            AddSingleClip(props, "Trash Lump", "Sprites/World/Props/trashlump");
            AddSingleClip(props, "Water Bucket", "Sprites/World/Props/water buket");
            _entries.Add(props);

            GalleryEntry soul = new GalleryEntry
            {
                Key = "soul",
                DisplayName = "Soul",
                Aliases = new[] { "soul", "cyan soul", "heart" },
                Description = "'The very representation of your being! Your soul!' Kidding, kidding. A lazy way to represent Owen's body in a neon world."
            };
            AddSingleClip(soul, "Cyan Soul", "Sprites/Combat/CyanSoul");
            _entries.Add(soul);
        }

        private static Texture2D LoadCrisp(string resourcePath)
        {
            Texture2D tex = Resources.Load<Texture2D>(resourcePath);
            if (tex != null)
            {
                tex.filterMode = FilterMode.Point;
            }
            return tex;
        }

        private static void AddSingleClip(GalleryEntry entry, string label, string resourcePath)
        {
            Texture2D tex = LoadCrisp(resourcePath);
            if (tex != null)
            {
                entry.Clips.Add(new SpriteClip { Label = label, FrameTextures = new[] { tex }, Fps = 1f });
            }
        }

        private static void AddFramesClip(GalleryEntry entry, string label, float fps, params string[] resourcePaths)
        {
            List<Texture2D> list = new List<Texture2D>();
            foreach (string path in resourcePaths)
            {
                Texture2D tex = LoadCrisp(path);
                if (tex != null) list.Add(tex);
            }
            if (list.Count > 0)
            {
                entry.Clips.Add(new SpriteClip { Label = label, FrameTextures = list.ToArray(), Fps = fps });
            }
        }

        private static void AddStripClip(GalleryEntry entry, string label, string resourcePath, int frameCount, float fps)
        {
            Texture2D tex = LoadCrisp(resourcePath);
            if (tex != null)
            {
                entry.Clips.Add(new SpriteClip { Label = label, StripTexture = tex, StripFrameCount = frameCount, Fps = fps });
            }
        }
    }
}
