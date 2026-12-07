using System;
using System.Collections;
using System.Collections.Generic;
using DigiPurity.Core;
using DigiPurity.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace DigiPurity.UI
{
    public class TitleScreenController : MonoBehaviour
    {
        public enum TitlePhase
        {
            TvPowerOn,
            PreProtocolPause,
            ProtocolFlicker,
            PreTypingPause,
            IntroTyping,
            IntroHover,
            IntroRising,
            MenuActive
        }

        public enum MenuState
        {
            Main,
            Controls,
            Settings,
            SoundTest,
            Backstage
        }

        private static TitleScreenController _instance;

        [Header("Cinematic Intro Sequence")]
        [Tooltip("Enable VHS TV turn-on and typing sequence on startup.")]
        [SerializeField]
        private bool enableIntroSequence = true;

        [SerializeField]
        private float tvPowerDuration = 2.65f;

        [SerializeField]
        private float preProtocolDuration = 1.6f;

        [SerializeField]
        private float preTypingDuration = 0.4f;

        [SerializeField]
        private float letterTypeInterval = 0.32f;

        [SerializeField]
        private float hoverPauseDuration = 0.75f;

        [SerializeField]
        private float riseDuration = 0.9f;

        [Header("Scene Transition")]
        [Tooltip("Target scene to load when pressing Play (e.g. 'SampleScene' or 'TestScene').")]
        [SerializeField]
        private string firstSceneName = "SampleScene";

        [Tooltip("Duration of the fade to black when starting game.")]
        [SerializeField]
        private float startFadeDuration = 0.6f;

        [Header("Audio")]
        [Tooltip("Title background theme (falls back to Abandonware.mp3 or Daycare.mp3 if unassigned).")]
        [SerializeField]
        private AudioClip titleBgm;

        [Range(0f, 1f)]
        [SerializeField]
        private float bgmVolume = 0.5f;

        [Header("Runtime Auto-Bootstrap")]
        [Tooltip("If true, automatically appears when hitting Play in the first scene if not already instantiated.")]
        [SerializeField]
        private bool autoBootstrapEnabled = true;

        private const string FullTitle = "DIGIPURITY";

        private TitlePhase _currentPhase;
        private float _phaseTimer;
        private int _typedLettersCount;
        private float _typeTimer;
        private float _hoverTimer;
        private float _riseTimer;
        private float _titleY = 205f;
        private float _compressT;
        private float _menuActiveTimer;

        private readonly List<string> _protocolLines = new List<string>();
        private Coroutine _protocolRoutine;
        private bool _protocolStarted;

        private float _tvBeamProgress;
        private float _protocolAlpha;
        private float _vhsTrackingY;
        private int _startupFramesRemaining = 4;
        private bool _crtAudioTriggered;

        private MenuState _currentState;
        private int _mainMenuIndex;
        private int _settingsIndex;
        private readonly string[] _mainMenuItems = new string[4] { "START GAME", "CONTROLS", "SETTINGS", "QUIT" };

        private readonly SoundTestRoom _soundTestRoom = new SoundTestRoom();
        private BackstageRoom _backstageRoom;
        private string _secretCodeBuffer = string.Empty;
        private bool _textInputHooked;
        private bool _backstageRevealed;
        private float _backstageGlitchTimer;

        private int _masterVol = 100;
        private int _musicVol = 100;
        private int _sfxVol = 100;
        private bool _isFullscreen = true;

        private bool _isStartingGame;
        private float _soulBlinkTimer;
        private bool _soulBlinkVisible = true;
        private float _inputCooldown;

        private AudioSource _bgmSource;
        private AudioSource _sfxSource;
        private AudioClip _sndCrtTurnOn;
        private AudioClip _sndImpact;
        private AudioClip _sndFinalImpact;
        private AudioClip _sndMove;
        private AudioClip _sndSelect;
        private AudioClip _sndBack;
        private AudioClip _sndKeyBlip;

        private Texture2D _cyanSoulTex;
        private Texture2D _pixelTex;
        private Texture2D _crtBezelTex;
        private Texture2D[] _tvStaticFrames;

        public static TitleScreenController Instance => _instance;

        public bool AutoBootstrapEnabled => autoBootstrapEnabled;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrapOnPlay()
        {
            if (UnityEngine.Object.FindAnyObjectByType<TitleScreenController>() == null && PlayerPrefs.GetInt("DIGIPURITY_DISABLE_TITLE_AUTOBOOT", 0) == 0)
            {
                GameObject gameObject = new GameObject("TitleScreenController (Auto)");
                if (!gameObject.AddComponent<TitleScreenController>().autoBootstrapEnabled)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                UnityEngine.Object.Destroy(gameObject);
                return;
            }
            _instance = this;
            LoadSettings();
            EnsureAudioSources();
            EnsureTextures();
            GenerateAudioClips();
            _backstageRoom = new BackstageRoom(_soundTestRoom);
            _backstageRoom.Initialize(_bgmSource, _sndMove, _sndSelect, _sndBack, _pixelTex, _cyanSoulTex, _tvStaticFrames, _sndKeyBlip);
        }

        private void OnEnable()
        {
            TryHookTextInput();
        }

        private void OnDisable()
        {
            if (_textInputHooked && Keyboard.current != null)
            {
                Keyboard.current.onTextInput -= OnTextInput;
                _textInputHooked = false;
            }
        }

        private void TryHookTextInput()
        {
            if (!_textInputHooked && Keyboard.current != null)
            {
                Keyboard.current.onTextInput += OnTextInput;
                _textInputHooked = true;
            }
        }

        private void OnTextInput(char ch)
        {
            if (_isStartingGame || _currentPhase != TitlePhase.MenuActive)
            {
                return;
            }

            if (_currentState == MenuState.Backstage)
            {
                _backstageRoom?.OnTextInput(ch);
                return;
            }

            if (_currentState == MenuState.Main && char.IsLetter(ch))
            {
                _secretCodeBuffer += char.ToLowerInvariant(ch);
                if (_secretCodeBuffer.Length > 16)
                {
                    _secretCodeBuffer = _secretCodeBuffer.Substring(_secretCodeBuffer.Length - 16);
                }
                if (_secretCodeBuffer.EndsWith("soundtest", StringComparison.Ordinal))
                {
                    _secretCodeBuffer = string.Empty;
                    OpenSoundTestRoom();
                }
                else if (_secretCodeBuffer.EndsWith("backstage", StringComparison.Ordinal))
                {
                    _secretCodeBuffer = string.Empty;
                    _backstageRevealed = true;
                    OpenBackstageRoom();
                }
            }
        }

        private void OpenSoundTestRoom()
        {
            PlaySfx(_sndSelect);
            _soundTestRoom.Initialize(_bgmSource, _sndMove, _sndSelect, _sndBack, _pixelTex, _cyanSoulTex);
            _soundTestRoom.Open();
            _currentState = MenuState.SoundTest;
        }

        private void OpenBackstageRoom()
        {
            PlaySfx(_sndSelect);
            if (_backstageRoom == null)
            {
                _backstageRoom = new BackstageRoom(_soundTestRoom);
            }
            _backstageRoom.Initialize(_bgmSource, _sndMove, _sndSelect, _sndBack, _pixelTex, _cyanSoulTex, _tvStaticFrames, _sndKeyBlip);
            _backstageRoom.Open();
            _currentState = MenuState.Backstage;
            _inputCooldown = 0.18f;
        }

        private void Start()
        {
            ApplyAudioSettings();
            Screen.fullScreen = _isFullscreen;

            OverworldPlayerController overworldPlayerController = UnityEngine.Object.FindAnyObjectByType<OverworldPlayerController>();
            if (overworldPlayerController != null)
            {
                overworldPlayerController.InputLocked = true;
            }

            if (!enableIntroSequence)
            {
                SkipIntroImmediately();
                return;
            }

            _currentPhase = TitlePhase.TvPowerOn;
            _phaseTimer = 0f;
            _tvBeamProgress = 0f;
            _protocolAlpha = 0f;
            _titleY = 205f;
            _compressT = 0f;
            _startupFramesRemaining = 4;
            _crtAudioTriggered = false;
            _protocolStarted = false;
            _protocolLines.Clear();
        }

        private void Update()
        {
            TryHookTextInput();
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.033f);
            _vhsTrackingY = (_vhsTrackingY + dt * 45f) % 480f;

            if (_isStartingGame)
            {
                _soulBlinkTimer += dt;
                if (_soulBlinkTimer >= 0.08f)
                {
                    _soulBlinkTimer = 0f;
                    _soulBlinkVisible = !_soulBlinkVisible;
                }
                return;
            }

            if (_startupFramesRemaining > 0)
            {
                _startupFramesRemaining--;
                return;
            }

            if (!_crtAudioTriggered && _currentPhase == TitlePhase.TvPowerOn)
            {
                _crtAudioTriggered = true;
                PlaySfx(_sndCrtTurnOn);
            }

            if (_currentPhase != TitlePhase.MenuActive)
            {
                UpdateIntroSequence(dt);
                return;
            }

            _menuActiveTimer += dt;
            if (_backstageGlitchTimer > 0f)
            {
                _backstageGlitchTimer = Mathf.Max(0f, _backstageGlitchTimer - dt);
            }
            if (_inputCooldown > 0f)
            {
                _inputCooldown -= dt;
            }
            HandleInput();
        }

        private void UpdateIntroSequence(float dt)
        {
            if (GetAnySkipPressed())
            {
                SkipIntroImmediately();
                return;
            }

            switch (_currentPhase)
            {
                case TitlePhase.TvPowerOn:
                    _phaseTimer += dt;
                    _tvBeamProgress = Mathf.Clamp01(_phaseTimer / tvPowerDuration);
                    if (_phaseTimer >= tvPowerDuration)
                    {
                        _currentPhase = TitlePhase.PreProtocolPause;
                        _phaseTimer = 0f;
                    }
                    break;

                case TitlePhase.PreProtocolPause:
                    _phaseTimer += dt;
                    if (_phaseTimer >= preProtocolDuration)
                    {
                        _currentPhase = TitlePhase.ProtocolFlicker;
                        _phaseTimer = 0f;
                    }
                    break;

                case TitlePhase.ProtocolFlicker:
                    if (!_protocolStarted)
                    {
                        _protocolStarted = true;
                        _protocolRoutine = StartCoroutine(RunProtocolTerminalRoutine());
                    }
                    break;

                case TitlePhase.PreTypingPause:
                    _phaseTimer += dt;
                    if (_phaseTimer >= preTypingDuration)
                    {
                        _currentPhase = TitlePhase.IntroTyping;
                        _typedLettersCount = 0;
                        _typeTimer = 0.15f;
                        _compressT = 0f;
                    }
                    break;

                case TitlePhase.IntroTyping:
                    _typeTimer -= dt;
                    if (_typeTimer <= 0f)
                    {
                        if (_typedLettersCount < FullTitle.Length)
                        {
                            _typedLettersCount++;
                            bool isFinal = _typedLettersCount == FullTitle.Length;
                            TriggerImpact(isFinal);
                            _typeTimer = letterTypeInterval;
                        }
                        else
                        {
                            _currentPhase = TitlePhase.IntroHover;
                            _hoverTimer = hoverPauseDuration;
                        }
                    }
                    break;

                case TitlePhase.IntroHover:
                {
                    _hoverTimer -= dt;
                    float t = Mathf.Clamp01(1f - _hoverTimer / Mathf.Max(0.01f, hoverPauseDuration));
                    _compressT = Mathf.SmoothStep(0f, 0.45f, t);
                    if (_hoverTimer <= 0f)
                    {
                        _currentPhase = TitlePhase.IntroRising;
                        _riseTimer = 0f;
                    }
                    break;
                }

                case TitlePhase.IntroRising:
                {
                    _riseTimer += dt;
                    float progress = Mathf.Clamp01(_riseTimer / riseDuration);
                    float smooth = Mathf.SmoothStep(0f, 1f, progress);
                    _titleY = Mathf.Lerp(205f, 36f, smooth);
                    _compressT = Mathf.SmoothStep(0.45f, 1f, Mathf.Clamp01(progress / 0.85f));
                    if (progress >= 1f)
                    {
                        _titleY = 36f;
                        _compressT = 1f;
                        _currentPhase = TitlePhase.MenuActive;
                        PlayTitleMusic();
                    }
                    break;
                }
            }
        }

        private IEnumerator RunProtocolTerminalRoutine()
        {
            _protocolLines.Clear();
            _protocolAlpha = 1f;

            yield return TypeProtocolLine("> consciousness digitization protocol", 0.062f);
            yield return new WaitForSecondsRealtime(0.32f);
            _protocolLines.Add("initiated");
            PlaySfx(_sndKeyBlip);
            yield return new WaitForSecondsRealtime(0.5f);

            yield return TypeProtocolLine("> run func: owenpsychconstruct", 0.058f);
            yield return new WaitForSecondsRealtime(0.28f);
            yield return TypeProtocolDotsLine("waiting", 0.42f);
            yield return TypeProtocolDotsLine("waiting", 0.42f);
            _protocolLines.Add("initialized");
            PlaySfx(_sndKeyBlip);
            yield return new WaitForSecondsRealtime(0.5f);

            yield return TypeProtocolLine("> run func: pushtowww", 0.058f);
            yield return new WaitForSecondsRealtime(0.28f);
            yield return TypeProtocolDotsLine("pushing", 0.42f);
            yield return TypeProtocolDotsLine("pushing", 0.42f);
            _protocolLines.Add("pushed");
            PlaySfx(_sndKeyBlip);
            yield return new WaitForSecondsRealtime(0.5f);

            yield return TypeProtocolLine("> close", 0.068f);
            yield return new WaitForSecondsRealtime(0.32f);
            _protocolLines.Add("goodbye");
            PlaySfx(_sndKeyBlip);
            yield return new WaitForSecondsRealtime(1f);

            float fadeTimer = 0f;
            while (fadeTimer < 0.28f)
            {
                fadeTimer += Time.unscaledDeltaTime;
                _protocolAlpha = (UnityEngine.Random.value > 0.45f) ? UnityEngine.Random.Range(0.15f, 0.55f) : 0f;
                yield return null;
            }

            _protocolAlpha = 0f;
            _protocolLines.Clear();
            _currentPhase = TitlePhase.PreTypingPause;
            _phaseTimer = 0f;
            _protocolRoutine = null;
        }

        private IEnumerator TypeProtocolLine(string fullLine, float charDelay)
        {
            int idx = _protocolLines.Count;
            _protocolLines.Add(string.Empty);
            for (int i = 1; i <= fullLine.Length; i++)
            {
                _protocolLines[idx] = fullLine.Substring(0, i);
                if (fullLine[i - 1] != ' ')
                {
                    PlaySfx(_sndKeyBlip);
                }
                float jitter = UnityEngine.Random.Range(0.75f, 1.35f);
                yield return new WaitForSecondsRealtime(charDelay * jitter);
            }
        }

        private IEnumerator TypeProtocolDotsLine(string word, float dotDelay)
        {
            int idx = _protocolLines.Count;
            _protocolLines.Add(word);
            PlaySfx(_sndKeyBlip);
            for (int d = 0; d < 3; d++)
            {
                yield return new WaitForSecondsRealtime(dotDelay);
                _protocolLines[idx] += " .";
                PlaySfx(_sndKeyBlip);
            }
            yield return new WaitForSecondsRealtime(0.28f);
        }

        private void TriggerImpact(bool isFinal)
        {
            PlaySfx(isFinal ? _sndFinalImpact : _sndImpact);
        }

        private void SkipIntroImmediately()
        {
            if (_protocolRoutine != null)
            {
                StopCoroutine(_protocolRoutine);
                _protocolRoutine = null;
            }
            _protocolLines.Clear();
            _tvBeamProgress = 1f;
            _protocolAlpha = 0f;
            _typedLettersCount = FullTitle.Length;
            _titleY = 36f;
            _compressT = 1f;
            _startupFramesRemaining = 0;
            _crtAudioTriggered = true;
            _currentPhase = TitlePhase.MenuActive;
            _menuActiveTimer = 0f;
            PlayTitleMusic();
        }

        private void HandleInput()
        {
            if (_inputCooldown > 0f)
            {
                return;
            }

            bool upPressed = GetUpPressed();
            bool downPressed = GetDownPressed();
            bool leftPressed = GetLeftPressed();
            bool rightPressed = GetRightPressed();
            bool confirmPressed = GetConfirmPressed();
            bool cancelPressed = GetCancelPressed();

            switch (_currentState)
            {
                case MenuState.Main:
                    if (upPressed)
                    {
                        _mainMenuIndex = (_mainMenuIndex - 1 + _mainMenuItems.Length) % _mainMenuItems.Length;
                        PlaySfx(_sndMove);
                        _inputCooldown = 0.12f;
                    }
                    else if (downPressed)
                    {
                        _mainMenuIndex = (_mainMenuIndex + 1) % _mainMenuItems.Length;
                        PlaySfx(_sndMove);
                        _inputCooldown = 0.12f;
                    }
                    else if (confirmPressed)
                    {
                        ExecuteMainMenuChoice(_mainMenuIndex);
                    }
                    break;

                case MenuState.Controls:
                    if (confirmPressed || cancelPressed)
                    {
                        _currentState = MenuState.Main;
                        PlaySfx(_sndBack);
                        _inputCooldown = 0.15f;
                    }
                    break;

                case MenuState.Settings:
                {
                    // Pressing DOWN past BACK (index 4) easily reveals & highlights the subtle Backstage row (index 5)
                    int settingsCount = 6;
                    if (upPressed)
                    {
                        if (_settingsIndex == 0 && !_backstageRevealed)
                        {
                            _settingsIndex = 4;
                        }
                        else
                        {
                            _settingsIndex = (_settingsIndex - 1 + settingsCount) % settingsCount;
                        }
                        PlaySfx(_sndMove);
                        _inputCooldown = 0.12f;
                    }
                    else if (downPressed)
                    {
                        if (_settingsIndex == 4 && !_backstageRevealed)
                        {
                            _backstageRevealed = true;
                            _backstageGlitchTimer = 0.22f;
                            _settingsIndex = 5;
                            PlaySfx(_sndKeyBlip);
                        }
                        else
                        {
                            _settingsIndex = (_settingsIndex + 1) % settingsCount;
                            PlaySfx(_sndMove);
                        }
                        _inputCooldown = 0.12f;
                    }
                    else if (leftPressed)
                    {
                        if (_settingsIndex < 4)
                        {
                            AdjustSetting(_settingsIndex, -1);
                            PlaySfx(_sndMove);
                            _inputCooldown = 0.12f;
                        }
                    }
                    else if (rightPressed)
                    {
                        if (_settingsIndex < 4)
                        {
                            AdjustSetting(_settingsIndex, 1);
                            PlaySfx(_sndMove);
                            _inputCooldown = 0.12f;
                        }
                    }
                    else if (confirmPressed)
                    {
                        if (_settingsIndex == 3)
                        {
                            AdjustSetting(3, 1);
                            PlaySfx(_sndSelect);
                        }
                        else if (_settingsIndex == 4)
                        {
                            SaveSettings();
                            _currentState = MenuState.Main;
                            PlaySfx(_sndBack);
                            _inputCooldown = 0.15f;
                        }
                        else if (_settingsIndex == 5)
                        {
                            SaveSettings();
                            OpenBackstageRoom();
                        }
                    }
                    else if (cancelPressed)
                    {
                        SaveSettings();
                        _currentState = MenuState.Main;
                        PlaySfx(_sndBack);
                        _inputCooldown = 0.15f;
                    }
                    break;
                }

                case MenuState.SoundTest:
                {
                    float effectiveVol = bgmVolume * (_musicVol / 100f) * (_masterVol / 100f);
                    if (_soundTestRoom.HandleInput(Time.unscaledDeltaTime, PlaySfx, effectiveVol))
                    {
                        _currentState = MenuState.Main;
                        _inputCooldown = 0.18f;
                        PlayTitleMusic();
                    }
                    break;
                }

                case MenuState.Backstage:
                {
                    float effectiveVol = bgmVolume * (_musicVol / 100f) * (_masterVol / 100f);
                    if (_backstageRoom != null && _backstageRoom.HandleInput(Time.unscaledDeltaTime, PlaySfx, effectiveVol, PlayTitleMusic))
                    {
                        _currentState = MenuState.Settings;
                        _settingsIndex = _backstageRevealed ? 5 : 4;
                        _inputCooldown = 0.18f;
                        PlayTitleMusic();
                    }
                    break;
                }
            }
        }

        private bool GetUpPressed()
        {
            Keyboard current = Keyboard.current;
            if (current != null && (current.upArrowKey.wasPressedThisFrame || current.wKey.wasPressedThisFrame))
            {
                return true;
            }
            Gamepad current2 = Gamepad.current;
            if (current2 != null && (current2.dpad.up.wasPressedThisFrame || current2.leftStick.up.wasPressedThisFrame))
            {
                return true;
            }
            return false;
        }

        private bool GetDownPressed()
        {
            Keyboard current = Keyboard.current;
            if (current != null && (current.downArrowKey.wasPressedThisFrame || current.sKey.wasPressedThisFrame))
            {
                return true;
            }
            Gamepad current2 = Gamepad.current;
            if (current2 != null && (current2.dpad.down.wasPressedThisFrame || current2.leftStick.down.wasPressedThisFrame))
            {
                return true;
            }
            return false;
        }

        private bool GetLeftPressed()
        {
            Keyboard current = Keyboard.current;
            if (current != null && (current.leftArrowKey.wasPressedThisFrame || current.aKey.wasPressedThisFrame))
            {
                return true;
            }
            Gamepad current2 = Gamepad.current;
            if (current2 != null && (current2.dpad.left.wasPressedThisFrame || current2.leftStick.left.wasPressedThisFrame))
            {
                return true;
            }
            return false;
        }

        private bool GetRightPressed()
        {
            Keyboard current = Keyboard.current;
            if (current != null && (current.rightArrowKey.wasPressedThisFrame || current.dKey.wasPressedThisFrame))
            {
                return true;
            }
            Gamepad current2 = Gamepad.current;
            if (current2 != null && (current2.dpad.right.wasPressedThisFrame || current2.leftStick.right.wasPressedThisFrame))
            {
                return true;
            }
            return false;
        }

        private bool GetConfirmPressed()
        {
            Keyboard current = Keyboard.current;
            if (current != null && (current.zKey.wasPressedThisFrame || current.enterKey.wasPressedThisFrame || current.numpadEnterKey.wasPressedThisFrame || current.spaceKey.wasPressedThisFrame))
            {
                return true;
            }
            Gamepad current2 = Gamepad.current;
            if (current2 != null && (current2.buttonSouth.wasPressedThisFrame || current2.startButton.wasPressedThisFrame))
            {
                return true;
            }
            return false;
        }

        private bool GetCancelPressed()
        {
            Keyboard current = Keyboard.current;
            if (current != null && (current.xKey.wasPressedThisFrame || current.leftShiftKey.wasPressedThisFrame || current.rightShiftKey.wasPressedThisFrame || current.escapeKey.wasPressedThisFrame))
            {
                return true;
            }
            Gamepad current2 = Gamepad.current;
            if (current2 != null && (current2.buttonEast.wasPressedThisFrame || current2.selectButton.wasPressedThisFrame))
            {
                return true;
            }
            return false;
        }

        private bool GetAnySkipPressed()
        {
            return GetConfirmPressed() || GetCancelPressed();
        }

        private void ExecuteMainMenuChoice(int index)
        {
            switch (index)
            {
                case 0:
                    PlaySfx(_sndSelect);
                    StartCoroutine(StartGameRoutine());
                    break;
                case 1:
                    PlaySfx(_sndSelect);
                    _currentState = MenuState.Controls;
                    _inputCooldown = 0.15f;
                    break;
                case 2:
                    PlaySfx(_sndSelect);
                    _currentState = MenuState.Settings;
                    _settingsIndex = 0;
                    _inputCooldown = 0.15f;
                    break;
                case 3:
                    PlaySfx(_sndBack);
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                    break;
            }
        }

        private void AdjustSetting(int index, int delta)
        {
            switch (index)
            {
                case 0:
                    _masterVol = Mathf.Clamp(_masterVol + delta * 10, 0, 100);
                    ApplyAudioSettings();
                    break;
                case 1:
                    _musicVol = Mathf.Clamp(_musicVol + delta * 10, 0, 100);
                    ApplyAudioSettings();
                    break;
                case 2:
                    _sfxVol = Mathf.Clamp(_sfxVol + delta * 10, 0, 100);
                    ApplyAudioSettings();
                    break;
                case 3:
                    _isFullscreen = !_isFullscreen;
                    Screen.fullScreen = _isFullscreen;
                    PlayerPrefs.SetInt("DIGIPURITY_FULLSCREEN", _isFullscreen ? 1 : 0);
                    break;
            }
            SaveSettings();
        }

        private IEnumerator StartGameRoutine()
        {
            _isStartingGame = true;
            _soulBlinkVisible = false;
            yield return new WaitForSecondsRealtime(0.1f);
            _soulBlinkVisible = true;
            yield return new WaitForSecondsRealtime(0.1f);
            _soulBlinkVisible = false;
            yield return new WaitForSecondsRealtime(0.1f);
            _soulBlinkVisible = true;
            yield return new WaitForSecondsRealtime(0.25f);

            StartCoroutine(FadeOutTitleBgm(startFadeDuration));

            if (ScreenFader.Instance != null)
            {
                ScreenFader.Instance.Transition(() =>
                {
                    LoadTargetScene();
                }, startFadeDuration, () =>
                {
                    OverworldPlayerController overworldPlayerController = UnityEngine.Object.FindAnyObjectByType<OverworldPlayerController>();
                    if (overworldPlayerController != null)
                    {
                        overworldPlayerController.InputLocked = false;
                    }
                });
            }
            else
            {
                LoadTargetScene();
            }
        }

        private void LoadTargetScene()
        {
            string activeName = SceneManager.GetActiveScene().name;
            if (!string.IsNullOrEmpty(firstSceneName) && firstSceneName != activeName && Application.CanStreamedLevelBeLoaded(firstSceneName))
            {
                SceneManager.LoadScene(firstSceneName);
                return;
            }
            OverworldPlayerController overworldPlayerController = UnityEngine.Object.FindAnyObjectByType<OverworldPlayerController>();
            if (overworldPlayerController != null)
            {
                overworldPlayerController.InputLocked = false;
            }
            gameObject.SetActive(false);
        }

        private IEnumerator FadeOutTitleBgm(float duration)
        {
            if (_bgmSource == null || !_bgmSource.isPlaying)
            {
                yield break;
            }
            float startVol = _bgmSource.volume;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                _bgmSource.volume = Mathf.Lerp(startVol, 0f, elapsed / duration);
                yield return null;
            }
            _bgmSource.Stop();
        }

        private void OnGUI()
        {
            GUI.depth = -100;
            Font mainFont = GameFonts.MainFont;
            if (mainFont != null)
            {
                GUI.skin.font = mainFont;
            }

            Rect rect = Get43ScreenPixelRect();
            GUI.color = Color.black;
            if (rect.x > 0.5f)
            {
                GUI.DrawTexture(new Rect(0f, 0f, rect.x, Screen.height), _pixelTex);
                GUI.DrawTexture(new Rect(rect.x + rect.width, 0f, rect.x + 4f, Screen.height), _pixelTex);
            }
            if (rect.y > 0.5f)
            {
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, rect.y), _pixelTex);
                GUI.DrawTexture(new Rect(0f, rect.y + rect.height, Screen.width, rect.y + 4f), _pixelTex);
            }

            Matrix4x4 prevMatrix = GUI.matrix;
            float scaleX = rect.width / 640f;
            float scaleY = rect.height / 480f;
            GUI.matrix = Matrix4x4.TRS(new Vector3(rect.x, rect.y, 0f), Quaternion.identity, new Vector3(scaleX, scaleY, 1f));

            GUI.BeginGroup(new Rect(0f, 0f, 640f, 480f));
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(0f, 0f, 640f, 480f), _pixelTex);
            GUI.color = Color.white;

            if (_currentPhase == TitlePhase.TvPowerOn)
            {
                DrawVintageTvOpeningAnimation();
            }
            else
            {
                if (_currentPhase == TitlePhase.ProtocolFlicker)
                {
                    DrawProtocolSplash();
                }
                else if (_currentPhase >= TitlePhase.IntroTyping)
                {
                    if (_currentPhase == TitlePhase.MenuActive && _currentState == MenuState.Backstage)
                    {
                        _backstageRoom?.Draw(mainFont);
                    }
                    else
                    {
                        DrawTitleHeader();
                        if (_currentPhase == TitlePhase.MenuActive)
                        {
                            switch (_currentState)
                            {
                                case MenuState.Main:
                                    DrawMainMenuBox();
                                    break;
                                case MenuState.Controls:
                                    DrawControlsBox();
                                    break;
                                case MenuState.Settings:
                                    DrawSettingsBox();
                                    break;
                                case MenuState.SoundTest:
                                    _soundTestRoom.Draw(mainFont);
                                    break;
                            }
                        }
                    }
                }
                DrawVhsOverlay();
            }

            GUI.EndGroup();
            GUI.matrix = prevMatrix;
            GUI.color = Color.white;
        }

        private void DrawVintageTvOpeningAnimation()
        {
            float p = _tvBeamProgress;
            float cx = 320f;
            float cy = 240f;

            if (p < 0.58f)
            {
                GUI.color = new Color(0.095f, 0.102f, 0.118f, 1f);
                GUI.DrawTexture(new Rect(0f, 0f, 640f, 480f), _pixelTex);
                GUI.color = new Color(1f, 1f, 1f, 0.025f);
                GUI.DrawTexture(new Rect(40f, 34f, 220f, 16f), _pixelTex);
                GUI.DrawTexture(new Rect(40f, 34f, 18f, 140f), _pixelTex);
            }

            if (p >= 0.16f)
            {
                if (p < 0.3f)
                {
                    float dotSize = 12f;
                    GUI.color = new Color(1f, 1f, 1f, 0.25f);
                    GUI.DrawTexture(new Rect(cx - 10f, cy - 10f, 20f, 20f), _pixelTex);
                    GUI.color = Color.white;
                    GUI.DrawTexture(new Rect(cx - dotSize * 0.5f, cy - dotSize * 0.5f, dotSize, dotSize), _pixelTex);
                }
                else if (p < 0.44f)
                {
                    float lineH = 8f;
                    float coreW = 48f;
                    float coreH = 34f;
                    GUI.color = new Color(0.85f, 0.95f, 1f, 0.28f);
                    GUI.DrawTexture(new Rect(0f, cy - lineH * 0.5f - 3f, 640f, lineH + 6f), _pixelTex);
                    GUI.DrawTexture(new Rect(cx - coreW * 0.5f - 4f, cy - coreH * 0.5f - 4f, coreW + 8f, coreH + 8f), _pixelTex);
                    GUI.color = Color.white;
                    GUI.DrawTexture(new Rect(0f, cy - lineH * 0.5f, 640f, lineH), _pixelTex);
                    GUI.DrawTexture(new Rect(cx - coreW * 0.5f, cy - coreH * 0.5f, coreW, coreH), _pixelTex);
                }
                else if (p < 0.58f)
                {
                    float t = Mathf.Clamp01((p - 0.44f) / 0.05f);
                    float expandH = Mathf.Lerp(34f, 480f, t);
                    float y = (480f - expandH) * 0.5f;
                    GUI.color = Color.white;
                    GUI.DrawTexture(new Rect(0f, y, 640f, expandH), _pixelTex);
                }
                else if (p < 0.9f)
                {
                    DrawAnimatedTvStatic(new Rect(0f, 0f, 640f, 480f), 0.96f);
                    float barY = (p - 0.58f) / 0.32f * 1.6f * 480f % 520f - 40f;
                    GUI.color = new Color(0.05f, 0.08f, 0.12f, 0.48f);
                    GUI.DrawTexture(new Rect(0f, barY, 640f, 28f), _pixelTex);
                    GUI.color = new Color(0.35f, 0.75f, 0.95f, 0.25f);
                    GUI.DrawTexture(new Rect(0f, barY + 28f, 640f, 6f), _pixelTex);
                    GUI.color = new Color(0f, 0f, 0f, 0.22f);
                    for (int i = 0; i < 480; i += 4)
                    {
                        GUI.DrawTexture(new Rect(0f, i, 640f, 2f), _pixelTex);
                    }
                }
                else
                {
                    float fadeT = (p - 0.9f) / 0.1f;
                    float staticAlpha = Mathf.Lerp(0.9f, 0f, fadeT);
                    if (staticAlpha > 0.005f)
                    {
                        DrawAnimatedTvStatic(new Rect(0f, 0f, 640f, 480f), staticAlpha);
                    }
                    float lineY = Mathf.Lerp(240f, 480f, fadeT);
                    GUI.color = new Color(1f, 1f, 1f, (1f - fadeT) * 0.25f);
                    GUI.DrawTexture(new Rect(0f, lineY, 640f, 3f), _pixelTex);
                }
            }

            DrawCrtBezelOverlay();
        }

        private void DrawAnimatedTvStatic(Rect rect, float alpha)
        {
            if (_tvStaticFrames != null && _tvStaticFrames.Length != 0)
            {
                int idx = (int)(Time.unscaledTime * 25f) % _tvStaticFrames.Length;
                Texture2D frame = _tvStaticFrames[idx];
                if (frame != null)
                {
                    GUI.color = new Color(1f, 1f, 1f, alpha);
                    GUI.DrawTexture(rect, frame, ScaleMode.StretchToFill);
                    GUI.color = Color.white;
                }
            }
        }

        private void DrawProtocolSplash()
        {
            if (_protocolAlpha <= 0.01f || _protocolLines.Count == 0)
            {
                return;
            }

            GUIStyle cmdStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                normal = { textColor = new Color(0.88f, 0.9f, 0.92f, _protocolAlpha) }
            };
            GUIStyle outStyle = new GUIStyle(cmdStyle)
            {
                normal = { textColor = new Color(0.68f, 0.72f, 0.75f, _protocolAlpha * 0.92f) }
            };

            float startY = 76f;
            float lineHeight = 26f;
            bool showCursor = Mathf.FloorToInt(Time.unscaledTime * 3.5f) % 2 == 0;

            for (int i = 0; i < _protocolLines.Count; i++)
            {
                string line = _protocolLines[i];
                string display = (i == _protocolLines.Count - 1 && showCursor) ? (line + "_") : line;
                GUIStyle style = line.StartsWith(">") ? cmdStyle : outStyle;
                GUI.Label(new Rect(56f, startY + i * lineHeight, 528f, 24f), display, style);
            }
        }

        private void DrawVhsOverlay()
        {
            GUI.color = new Color(0f, 0f, 0f, 0.14f);
            for (int i = 0; i < 480; i += 4)
            {
                GUI.DrawTexture(new Rect(0f, i, 640f, 2f), _pixelTex);
            }
            float y = _vhsTrackingY;
            GUI.color = new Color(1f, 1f, 1f, 0.012f);
            GUI.DrawTexture(new Rect(0f, y - 4f, 640f, 22f), _pixelTex);
            GUI.color = new Color(1f, 1f, 1f, 0.018f);
            GUI.DrawTexture(new Rect(0f, y + 2f, 640f, 10f), _pixelTex);
            DrawCrtBezelOverlay();
            GUI.color = Color.white;
        }

        private void DrawCrtBezelOverlay()
        {
            if (_crtBezelTex != null)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(0f, 0f, 640f, 480f), _crtBezelTex);
            }
            GUI.color = Color.white;
        }

        private void DrawTitleHeader()
        {
            int visibleCount = (_currentPhase == TitlePhase.IntroTyping)
                ? Mathf.Clamp(_typedLettersCount, 0, FullTitle.Length)
                : FullTitle.Length;
            if (visibleCount <= 0)
            {
                return;
            }

            GUIStyle mainStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 42,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal =
                {
                    textColor = new Color(0.95f, 0.95f, 1f),
                    background = null
                },
                hover =
                {
                    textColor = new Color(0.95f, 0.95f, 1f),
                    background = null
                }
            };
            GUIStyle shadowStyle = new GUIStyle(mainStyle)
            {
                normal =
                {
                    textColor = new Color(0.12f, 0.35f, 0.45f, 0.7f),
                    background = null
                },
                hover =
                {
                    textColor = new Color(0.12f, 0.35f, 0.45f, 0.7f),
                    background = null
                }
            };

            float letterPitch = Mathf.Lerp(52f, 27f, _compressT);
            float mainOffsetX = 0f;
            float mainOffsetY = 0f;

            if (_currentPhase == TitlePhase.MenuActive && _menuActiveTimer >= 1.2f)
            {
                float elapsed = _menuActiveTimer - 1.2f;
                float ramp = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 14f));
                float fadeIn = Mathf.Clamp01(elapsed / 1f);
                float ampX = Mathf.Lerp(12f, 48f, ramp) * fadeIn;
                float ampY = Mathf.Lerp(2.5f, 8f, ramp) * fadeIn;
                mainOffsetX = Mathf.Sin(elapsed * 1.85f) * ampX;
                mainOffsetY = Mathf.Sin(elapsed * 1.85f * 2f) * ampY;

                float trailCount = Mathf.Lerp(3f, 10f, ramp);
                for (int i = Mathf.CeilToInt(trailCount); i >= 1; i--)
                {
                    float sampleT = elapsed - i * 0.055f;
                    if (sampleT <= 0f)
                    {
                        continue;
                    }
                    float sRamp = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(sampleT / 14f));
                    float sFadeIn = Mathf.Clamp01(sampleT / 1f);
                    float sAmpX = Mathf.Lerp(12f, 48f, sRamp) * sFadeIn;
                    float sAmpY = Mathf.Lerp(2.5f, 8f, sRamp) * sFadeIn;
                    float ox = Mathf.Sin(sampleT * 1.85f) * sAmpX;
                    float oy = Mathf.Sin(sampleT * 1.85f * 2f) * sAmpY;

                    float frac = i / Mathf.Max(1f, trailCount);
                    float edgeFade = Mathf.Clamp01(trailCount - (i - 1));
                    float alpha = Mathf.Pow(1f - frac * 0.85f, 1.4f) * Mathf.Lerp(0.32f, 0.44f, ramp) * fadeIn * edgeFade;
                    if (alpha <= 0.01f)
                    {
                        continue;
                    }

                    Color trailColor = Color.Lerp(new Color(0.28f, 0.92f, 1f, alpha), new Color(0.14f, 0.52f, 1f, alpha), frac);
                    GUIStyle trailStyle = new GUIStyle(mainStyle)
                    {
                        normal = { textColor = trailColor }
                    };
                    DrawSpacedTitleRow(visibleCount, letterPitch, ox, _titleY + oy, trailStyle);
                }
            }

            GUI.color = Color.white;
            DrawSpacedTitleRow(visibleCount, letterPitch, mainOffsetX + 2f, _titleY + mainOffsetY + 2f, shadowStyle);
            DrawSpacedTitleRow(visibleCount, letterPitch, mainOffsetX, _titleY + mainOffsetY, mainStyle);
        }

        private void DrawSpacedTitleRow(int visibleCount, float letterPitch, float offsetX, float baseY, GUIStyle style)
        {
            float half = (visibleCount - 1) * 0.5f;
            for (int i = 0; i < visibleCount; i++)
            {
                float x = 320f + (i - half) * letterPitch + offsetX;
                GUI.Label(new Rect(x - 24f, baseY, 48f, 60f), FullTitle[i].ToString(), style);
            }
        }

        private void DrawMainMenuBox()
        {
            Rect rect = new Rect(190f, 165f, 260f, 210f);
            DrawDeltaruneBox(rect, 3);

            GUIStyle itemStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };

            float startY = 185f;
            float spacing = 44f;
            float bobX = Mathf.Sin(Time.unscaledTime * 6.5f) * 2.5f;

            for (int i = 0; i < _mainMenuItems.Length; i++)
            {
                float y = startY + i * spacing;
                if (i == _mainMenuIndex)
                {
                    itemStyle.normal.textColor = new Color(1f, 0.92f, 0.2f);
                    if (_soulBlinkVisible)
                    {
                        DrawSoulCursor(new Rect(212f + bobX, y + 2f, 18f, 18f));
                    }
                }
                else
                {
                    itemStyle.normal.textColor = new Color(0.65f, 0.65f, 0.65f);
                }
                GUI.Label(new Rect(244f, y, 180f, 24f), _mainMenuItems[i], itemStyle);
            }

            GUIStyle hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.55f, 0.55f, 0.6f) }
            };
            GUI.Label(new Rect(0f, 415f, 640f, 24f), "[ Z / ENTER ] Confirm      [ ARROWS ] Select", hintStyle);
        }

        private void DrawControlsBox()
        {
            Rect rect = new Rect(46f, 150f, 548f, 250f);
            DrawDeltaruneBox(rect, 3);

            GUIStyle headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                normal = { textColor = new Color(0.3f, 0.95f, 0.9f) }
            };
            GUI.Label(new Rect(rect.x, rect.y + 12f, rect.width, 24f), "====== CONTROLS ======", headerStyle);

            GUIStyle labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                wordWrap = false,
                normal = { textColor = new Color(0.9f, 0.9f, 0.9f) }
            };
            GUIStyle valueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                wordWrap = false,
                normal = { textColor = new Color(1f, 0.92f, 0.2f) }
            };

            float y = rect.y + 44f;
            float step = 28f;
            DrawControlRow("MOVE OWEN / SOUL", "[ARROW KEYS] or [W A S D]", y, labelStyle, valueStyle);
            y += step;
            DrawControlRow("CONFIRM / ADVANCE", "[Z] or [ENTER] or [SPACE]", y, labelStyle, valueStyle);
            y += step;
            DrawControlRow("CANCEL / SPRINT (1.5x)", "[X] or [SHIFT] or [ESC]", y, labelStyle, valueStyle);
            y += step;
            DrawControlRow("COMBAT SLOW-DODGE", "[HOLD X / SHIFT] in Dodge Box", y, labelStyle, valueStyle);
            y += step;
            DrawControlRow("GRAZE BULLETS", "Skim close to bullets for TP", y, labelStyle, valueStyle);

            float backY = rect.y + rect.height - 34f;
            float bobX = Mathf.Sin(Time.unscaledTime * 6.5f) * 2.5f;
            DrawSoulCursor(new Rect(rect.x + 195f + bobX, backY + 2f, 16f, 16f));

            GUIStyle backStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                wordWrap = false,
                normal = { textColor = Color.white }
            };
            GUI.Label(new Rect(rect.x + 220f, backY, 220f, 22f), "BACK (Press X or Z)", backStyle);
        }

        private void DrawControlRow(string action, string keys, float y, GUIStyle labelStyle, GUIStyle valueStyle)
        {
            GUI.Label(new Rect(66f, y, 212f, 24f), action, labelStyle);
            GUI.Label(new Rect(280f, y, 300f, 24f), ":  " + keys, valueStyle);
        }

        private void DrawSettingsBox()
        {
            float boxHeight = _backstageRevealed ? 276f : 250f;
            float boxY = _backstageRevealed ? 136f : 150f;
            Rect rect = new Rect(80f, boxY, 480f, boxHeight);
            DrawDeltaruneBox(rect, 3);

            GUIStyle headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.3f, 0.95f, 0.9f) }
            };
            GUI.Label(new Rect(rect.x, rect.y + 12f, rect.width, 24f), "====== SETTINGS ======", headerStyle);

            GUIStyle labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold
            };

            float startY = rect.y + 44f;
            float step = _backstageRevealed ? 34f : 36f;
            float bobX = Mathf.Sin(Time.unscaledTime * 6.5f) * 2.5f;
            bool blinkCursor = Mathf.FloorToInt(Time.unscaledTime * 3.5f) % 2 == 0;
            string backstageLabel = blinkCursor ? "> BACKSTAGE_" : "> BACKSTAGE";

            string[] labels = _backstageRevealed
                ? new string[6] { "Master Volume", "Music Volume", "SFX Volume", "Display Mode", "BACK", backstageLabel }
                : new string[5] { "Master Volume", "Music Volume", "SFX Volume", "Display Mode", "BACK" };
            string[] values = _backstageRevealed
                ? new string[6]
                {
                    $"<  {_masterVol}%  >",
                    $"<  {_musicVol}%  >",
                    $"<  {_sfxVol}%  >",
                    _isFullscreen ? "[ FULLSCREEN ]" : "[ WINDOWED ]",
                    "",
                    "[ DEV ARCHIVE ]"
                }
                : new string[5]
                {
                    $"<  {_masterVol}%  >",
                    $"<  {_musicVol}%  >",
                    $"<  {_sfxVol}%  >",
                    _isFullscreen ? "[ FULLSCREEN ]" : "[ WINDOWED ]",
                    ""
                };

            for (int i = 0; i < labels.Length; i++)
            {
                float y = startY + i * step;
                bool selected = i == _settingsIndex;
                bool isBackstageRow = i == 5;

                if (selected)
                {
                    labelStyle.normal.textColor = isBackstageRow ? new Color(0.88f, 0.9f, 0.92f) : new Color(1f, 0.92f, 0.2f);
                    DrawSoulCursor(new Rect(100f + bobX, y + 2f, 16f, 16f));
                }
                else
                {
                    labelStyle.normal.textColor = isBackstageRow ? new Color(0.55f, 0.58f, 0.62f) : new Color(0.7f, 0.7f, 0.7f);
                }

                GUI.Label(new Rect(126f, y, 170f, 24f), labels[i], labelStyle);

                if (!string.IsNullOrEmpty(values[i]))
                {
                    GUIStyle valStyle = new GUIStyle(labelStyle)
                    {
                        alignment = TextAnchor.MiddleRight,
                        normal =
                        {
                            textColor = isBackstageRow
                                ? (selected ? new Color(0.85f, 0.88f, 0.9f) : new Color(0.48f, 0.52f, 0.56f))
                                : (selected ? Color.white : new Color(0.6f, 0.6f, 0.6f))
                        }
                    };
                    GUI.Label(new Rect(280f, y, 240f, 24f), values[i], valStyle);
                }
            }

            if (_backstageGlitchTimer > 0f)
            {
                float a = Mathf.Clamp01(_backstageGlitchTimer / 0.22f) * 0.4f;
                DrawAnimatedTvStatic(new Rect(rect.x + 3f, rect.y + 3f, rect.width - 6f, rect.height - 6f), a);
            }
            else if (!_backstageRevealed)
            {
                // Subtle low-contrast hint tucked at the very bottom edge of the Settings box
                GUIStyle whisperStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 10,
                    alignment = TextAnchor.MiddleRight,
                    normal = { textColor = new Color(0.26f, 0.3f, 0.34f, 0.65f) }
                };
                GUI.Label(new Rect(rect.x, rect.y + rect.height - 22f, rect.width - 14f, 16f), "...backstage", whisperStyle);
            }

            GUIStyle hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.5f, 0.5f, 0.55f) }
            };
            GUI.Label(new Rect(0f, 422f, 640f, 24f), "[ ARROWS ] Adjust Values      [ Z / X ] Return", hintStyle);
        }

        private void DrawDeltaruneBox(Rect rect, int borderWidth)
        {
            GUI.color = Color.black;
            GUI.DrawTexture(rect, _pixelTex);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, borderWidth), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y + rect.height - borderWidth, rect.width, borderWidth), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x, rect.y, borderWidth, rect.height), _pixelTex);
            GUI.DrawTexture(new Rect(rect.x + rect.width - borderWidth, rect.y, borderWidth, rect.height), _pixelTex);
            GUI.color = Color.white;
        }

        private void DrawSoulCursor(Rect rect)
        {
            if (_cyanSoulTex != null)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(rect, _cyanSoulTex, ScaleMode.ScaleToFit);
            }
            else
            {
                GUI.color = new Color(0.2f, 0.95f, 0.95f);
                GUI.DrawTexture(rect, _pixelTex);
                GUI.color = Color.white;
            }
        }

        private Rect Get43ScreenPixelRect()
        {
            float w = Screen.width;
            float h = Screen.height;
            float targetAspect = 4f / 3f;
            if (w / h > targetAspect)
            {
                float viewW = h * targetAspect;
                return new Rect((w - viewW) * 0.5f, 0f, viewW, h);
            }
            float viewH = w / targetAspect;
            float y = (h - viewH) * 0.5f;
            return new Rect(0f, y, w, viewH);
        }

        private void EnsureAudioSources()
        {
            if (_bgmSource == null)
            {
                GameObject bgmGo = new GameObject("Title_BGM");
                bgmGo.transform.SetParent(transform);
                _bgmSource = bgmGo.AddComponent<AudioSource>();
                _bgmSource.loop = true;
                _bgmSource.playOnAwake = false;
            }
            if (_sfxSource == null)
            {
                GameObject sfxGo = new GameObject("Title_SFX");
                sfxGo.transform.SetParent(transform);
                _sfxSource = sfxGo.AddComponent<AudioSource>();
                _sfxSource.loop = false;
                _sfxSource.playOnAwake = false;
            }
        }

        private void PlayTitleMusic()
        {
            if (_bgmSource == null)
            {
                return;
            }
            if (titleBgm == null)
            {
                titleBgm = LoadAudioClipDirect("Assets/Audio/Abandonware.mp3", AudioType.MPEG);
                if (titleBgm == null)
                {
                    titleBgm = LoadAudioClipDirect("Assets/Audio/Daycare.mp3", AudioType.MPEG);
                }
            }
            if (titleBgm != null && !_bgmSource.isPlaying)
            {
                _bgmSource.clip = titleBgm;
                _bgmSource.volume = bgmVolume * (_musicVol / 100f) * (_masterVol / 100f);
                _bgmSource.Play();
            }
        }

        private void PlaySfx(AudioClip clip)
        {
            if (clip != null && _sfxSource != null)
            {
                float volumeScale = (_sfxVol / 100f) * (_masterVol / 100f);
                _sfxSource.PlayOneShot(clip, volumeScale);
            }
        }

        private void LoadSettings()
        {
            _masterVol = PlayerPrefs.GetInt("DIGIPURITY_MASTER_VOL", 100);
            _musicVol = PlayerPrefs.GetInt("DIGIPURITY_MUSIC_VOL", 100);
            _sfxVol = PlayerPrefs.GetInt("DIGIPURITY_SFX_VOL", 100);
            _isFullscreen = PlayerPrefs.GetInt("DIGIPURITY_FULLSCREEN", Screen.fullScreen ? 1 : 0) == 1;
        }

        private void SaveSettings()
        {
            PlayerPrefs.SetInt("DIGIPURITY_MASTER_VOL", _masterVol);
            PlayerPrefs.SetInt("DIGIPURITY_MUSIC_VOL", _musicVol);
            PlayerPrefs.SetInt("DIGIPURITY_SFX_VOL", _sfxVol);
            PlayerPrefs.SetInt("DIGIPURITY_FULLSCREEN", _isFullscreen ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void ApplyAudioSettings()
        {
            AudioListener.volume = _masterVol / 100f;
            if (_bgmSource != null)
            {
                _bgmSource.volume = bgmVolume * (_musicVol / 100f) * (_masterVol / 100f);
            }
        }

        private void EnsureTextures()
        {
            if (_pixelTex == null)
            {
                _pixelTex = new Texture2D(1, 1);
                _pixelTex.SetPixel(0, 0, Color.white);
                _pixelTex.Apply();
            }
            if (_cyanSoulTex == null)
            {
                _cyanSoulTex = LoadTextureDirect("Assets/Sprites/Combat/CyanSoul.png");
            }
            if (_crtBezelTex == null)
            {
                _crtBezelTex = GenerateCrtBezelTexture();
            }
            if (_tvStaticFrames == null || _tvStaticFrames.Length == 0)
            {
                _tvStaticFrames = GenerateTvStaticFrames();
            }
        }

        private Texture2D[] GenerateTvStaticFrames()
        {
            int w = 214;
            int h = 160;
            int count = 4;
            Texture2D[] frames = new Texture2D[count];
            for (int i = 0; i < count; i++)
            {
                Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Repeat;
                Color32[] pixels = new Color32[w * h];
                for (int j = 0; j < pixels.Length; j++)
                {
                    byte b = (byte)((UnityEngine.Random.value > 0.5f) ? UnityEngine.Random.Range(165, 252) : UnityEngine.Random.Range(25, 115));
                    pixels[j] = new Color32(b, b, b, byte.MaxValue);
                }
                tex.SetPixels32(pixels);
                tex.Apply();
                frames[i] = tex;
            }
            return frames;
        }

        private Texture2D GenerateCrtBezelTexture()
        {
            int size = 256;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            float rx = 0.96f;
            float ry = 0.95f;
            float corner = 0.12f;

            for (int y = 0; y < size; y++)
            {
                float ny = (float)y / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (float)x / size * 2f - 1f;
                    float bx = nx * (1f + 0.055f * ny * ny);
                    float by = ny * (1f + 0.055f * nx * nx);

                    float dx = Mathf.Max(Mathf.Abs(bx) - (rx - corner), 0f);
                    float dy = Mathf.Max(Mathf.Abs(by) - (ry - corner), 0f);
                    float inside = Mathf.Max(Mathf.Abs(bx) - (rx - corner), Mathf.Abs(by) - (ry - corner));
                    float sdf = Mathf.Sqrt(dx * dx + dy * dy) + Mathf.Min(inside, 0f) - corner;

                    if (sdf >= 0f)
                    {
                        tex.SetPixel(x, y, Color.black);
                    }
                    else if (sdf > -0.015f)
                    {
                        float t = Mathf.InverseLerp(-0.015f, 0f, sdf);
                        float a = Mathf.Lerp(0.65f, 1f, t);
                        tex.SetPixel(x, y, new Color(0.01f, 0.01f, 0.015f, a));
                    }
                    else
                    {
                        float vig = Mathf.Clamp01(-sdf / 0.16f);
                        float a = (1f - vig) * 0.55f;
                        tex.SetPixel(x, y, new Color(0f, 0f, 0f, a));
                    }
                }
            }
            tex.Apply();
            return tex;
        }

        private void GenerateAudioClips()
        {
            _sndCrtTurnOn = CreateCrtPowerTone();
            _sndImpact = CreateHeavyImpactTone(0.35f, 130f, 38f);
            _sndFinalImpact = CreateHeavyImpactTone(0.65f, 150f, 28f);
            _sndMove = CreatePulseTone(440f, 0.045f, 0.16f);
            _sndSelect = CreateTwoToneChirp(587f, 880f, 0.12f, 0.22f);
            _sndBack = CreateTwoToneChirp(330f, 220f, 0.08f, 0.2f);
            _sndKeyBlip = CreatePulseTone(920f, 0.022f, 0.08f);
        }

        private AudioClip CreateCrtPowerTone()
        {
            int sampleRate = 44100;
            float duration = tvPowerDuration;
            int totalSamples = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float norm = t / duration;
                float val = 0f;

                if (norm < 0.04f)
                {
                    float env = 1f - norm / 0.04f;
                    val += (UnityEngine.Random.value * 2f - 1f) * 0.22f * env;
                    val += Mathf.Sin(Mathf.PI * 220f * t) * 0.18f * env;
                }
                if (norm >= 0.16f && norm < 0.58f)
                {
                    float p = (norm - 0.16f) / 0.42f;
                    float freq = Mathf.Lerp(260f, 1650f, Mathf.Pow(p, 0.65f));
                    val += Mathf.Sin(Mathf.PI * 2f * freq * t) * 0.06f * p;
                    val += Mathf.Sin(Mathf.PI * 120f * t) * 0.09f;
                }
                if (norm >= 0.58f && norm < 0.91f)
                {
                    val += (UnityEngine.Random.value * 2f - 1f) * 0.085f;
                    val += Mathf.Sin(Mathf.PI * 120f * t) * 0.06f;
                }
                if (norm >= 0.9f && norm < 0.93f)
                {
                    float env = 1f - (norm - 0.9f) / 0.03f;
                    val += (UnityEngine.Random.value * 2f - 1f) * 0.12f * env;
                }
                samples[i] = Mathf.Clamp(val * 0.65f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("snd_crt_turnon", totalSamples, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private AudioClip CreateHeavyImpactTone(float duration, float startFreq, float endFreq)
        {
            int sampleRate = 44100;
            int totalSamples = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float norm = t / duration;
                float freq = Mathf.Lerp(startFreq, endFreq, Mathf.Pow(norm, 0.35f));
                float decay = Mathf.Exp(-6f * norm);
                float sine = Mathf.Sin(Mathf.PI * 2f * freq * t);
                float square = Mathf.Sign(sine) * 0.25f;
                float val = sine * 0.7f + square;
                if (norm < 0.04f)
                {
                    val += (UnityEngine.Random.value * 2f - 1f) * 0.18f * (1f - norm / 0.04f);
                }
                samples[i] = Mathf.Clamp(val * 0.32f * decay, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create($"snd_impact_{startFreq}", totalSamples, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private AudioClip CreatePulseTone(float frequency, float duration, float amplitude)
        {
            int sampleRate = 44100;
            int totalSamples = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float env = 1f - t / duration;
                float wave = Mathf.Sign(Mathf.Sin(Mathf.PI * 2f * frequency * t));
                samples[i] = wave * amplitude * env;
            }

            AudioClip clip = AudioClip.Create("snd_pulse_" + frequency, totalSamples, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private AudioClip CreateTwoToneChirp(float freq1, float freq2, float duration, float amplitude)
        {
            int sampleRate = 44100;
            int totalSamples = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[totalSamples];
            int half = totalSamples / 2;

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float freq = (i < half) ? freq1 : freq2;
                float env = 1f - t / duration;
                float wave = Mathf.Sin(Mathf.PI * 2f * freq * t);
                samples[i] = wave * amplitude * env;
            }

            AudioClip clip = AudioClip.Create("snd_chirp", totalSamples, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        public static Texture2D LoadTextureDirect(string relativePath)
        {
            return RuntimeAssets.Load<Texture2D>(relativePath);
        }

        public static AudioClip LoadAudioClipDirect(string relativePath, AudioType type)
        {
            return RuntimeAssets.Load<AudioClip>(relativePath);
        }
    }
}
