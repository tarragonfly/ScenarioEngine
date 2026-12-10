using System.Collections.Generic;

using UnityEngine;

using Random = System.Random;

namespace ScenarioEngine
{
    [AddComponentMenu("Scenario Engine/Blend Shape Face")]
    public sealed class BlendShapeFace : MonoBehaviour
    {
        private const float FullBlendShapeWeight = 100f;
        private const float SecondsBetweenDoubleBlinks = 0.1f;

        [SerializeField]
        [Tooltip("The mesh whose blend shapes open the mouth and close the eyes, usually the head or body mesh.")]
        private SkinnedMeshRenderer _faceRenderer;

        [Header("Mouth")]
        [SerializeField]
        [Tooltip(
            "Blend shape that opens the mouth while this character's line voice plays, such as MTH_Open. " +
            "Empty turns lip sync off, for a character without a mouth.")]
        private string _mouthOpenShape;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("Voice loudness at or below which the mouth stays closed.")]
        private float _closedMouthLoudness = 0.02f;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("Voice loudness at which the mouth is fully open.")]
        private float _openMouthLoudness = 0.2f;

        [SerializeField, Range(0f, 100f)]
        [Tooltip("Blend shape weight of a fully open mouth.")]
        private float _openMouthWeight = 100f;

        [SerializeField, Min(0f)]
        [Tooltip("Seconds the mouth takes to follow the loudness. Higher values move it more smoothly and later. 0 follows at once.")]
        private float _mouthSmoothingSeconds = 0.05f;

        [SerializeField]
        [Tooltip(
            "Blend shape of the open mouth flattened to a line, such as MTH_Open_Flat. For a face whose Mouth Open Shape swaps " +
            "mouth drawings and shows no mouth at a partial weight. With it set, the open mouth blends between this shape and " +
            "Mouth Open Shape by the loudness, and their weights add up to Open Mouth Weight. Empty blends Mouth Open Shape itself, " +
            "unless a Half Open Mouth Shape is set.")]
        private string _flatMouthShape;

        [SerializeField]
        [Tooltip(
            "Blend shape that lowers the fully open mouth to half its height when both are at full weight, such as MTH_Open_Half. " +
            "For a face whose Mouth Open Shape swaps mouth drawings. With it set, Mouth Open Shape stays at Open Mouth Weight " +
            "while the mouth shows and this shape lowers it to the height the loudness asks for, no lower than half. " +
            "Used in place of Flat Mouth Shape when both are set and Uses Half Open Mouth Shape is on.")]
        private string _halfOpenMouthShape;

        [SerializeField]
        [Tooltip(
            "Off leaves Half Open Mouth Shape at 0 and blends with Flat Mouth Shape, or with Mouth Open Shape alone when that is " +
            "empty. Switch it in Play Mode to compare the two.")]
        private bool _usesHalfOpenMouthShape = true;

        [SerializeField, Range(0f, 1f)]
        [Tooltip(
            "With a Flat Mouth Shape or a Half Open Mouth Shape: the height, as a share of the full height, that the loudness " +
            "has to reach before the open mouth shows. Below it the mouth is closed.")]
        private float _smallestOpenMouthHeight = 0.25f;

        [SerializeField]
        [Tooltip(
            "Editor only: writes in the Game view whether the Half Open Mouth Shape, the Flat Mouth Shape or Mouth Open Shape alone " +
            "sets the open mouth's height.")]
        private bool _showsMouthShapeLabel;

        [Header("Blinking")]
        [SerializeField]
        [Tooltip("Close the eyes every few seconds. Leave it off when the pose animations blink.")]
        private bool _blinks;

        [SerializeField]
        [Tooltip("Blend shapes that close the eyes, such as EYE_Blink_L and EYE_Blink_R.")]
        private List<string> _blinkShapes = new List<string>();

        [SerializeField, Min(0f)]
        private float _shortestSecondsBetweenBlinks = 2f;

        [SerializeField, Min(0f)]
        private float _longestSecondsBetweenBlinks = 6f;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("Chance that a blink is followed right away by a second one.")]
        private float _doubleBlinkChance = 0.2f;

        [SerializeField, Min(0.01f)]
        [Tooltip("Seconds one blink takes to close and open the eyes.")]
        private float _blinkSeconds = 0.15f;

        private readonly Random _random = new Random();
        private readonly List<int> _blinkShapeIndices = new List<int>();
        private CharacterLook _look;
        private int _mouthOpenShapeIndex = -1;
        private int _flatMouthShapeIndex = -1;
        private int _halfOpenMouthShapeIndex = -1;
        private bool _hasFoundShapes;
        private float _mouthOpenAmount;
        private bool _isBlinking;
        private float _secondsUntilBlink;
        private float _blinkElapsedSeconds;
        private int _blinksLeft;

        private bool UsesHalfOpenShape => _usesHalfOpenMouthShape && _halfOpenMouthShapeIndex >= 0;

        private bool UsesFlatShape => !UsesHalfOpenShape && _flatMouthShapeIndex >= 0;

        private void OnValidate() => _hasFoundShapes = false;

        private void LateUpdate() => Advance(Time.deltaTime);

#if UNITY_EDITOR
        private void OnGUI()
        {
            if (!_showsMouthShapeLabel || !_hasFoundShapes || _mouthOpenShapeIndex < 0) return;

            GUIStyle style = new GUIStyle(GUI.skin.box)
            {
                fontSize = Mathf.Max(14, Screen.height / 28),
                alignment = TextAnchor.MiddleLeft,
                normal = {textColor = Color.white},
            };
            GUIContent label = new GUIContent($"{name} lipsync: {MouthShapeLabelText()}");
            Vector2 size = style.CalcSize(label);
            GUI.Box(new Rect(16f, 16f, size.x + 24f, size.y + 12f), label, style);
        }

        private string MouthShapeLabelText()
        {
            if (UsesHalfOpenShape) return $"Half Open Shape ({_halfOpenMouthShape})";
            if (UsesFlatShape) return $"Flat Shape ({_flatMouthShape})";
            return $"Mouth Open Shape only ({_mouthOpenShape})";
        }
#endif

        internal void Advance(float deltaSeconds)
        {
            if (_faceRenderer == null || _faceRenderer.sharedMesh == null) return;
            if (!_hasFoundShapes)
            {
                FindShapes();
                RestartBlinking();
            }

            if (_mouthOpenShapeIndex >= 0) MoveMouth(deltaSeconds);
            if (_blinks && _blinkShapeIndices.Count > 0) AdvanceBlinking(deltaSeconds);
        }

        public void CollectProblems(List<string> problems)
        {
            if (_faceRenderer == null || _faceRenderer.sharedMesh == null)
            {
                problems.Add("Blend Shape Face has no Face Renderer with a mesh.");
                return;
            }

            Mesh mesh = _faceRenderer.sharedMesh;
            CollectMouthProblems(mesh, problems);
            if (_blinks) CollectBlinkProblems(mesh, problems);
        }

        private void CollectMouthProblems(Mesh mesh, List<string> problems)
        {
            if (!string.IsNullOrEmpty(_mouthOpenShape))
            {
                if (mesh.GetBlendShapeIndex(_mouthOpenShape) < 0)
                    problems.Add($"Blend Shape Face: mesh '{mesh.name}' has no blend shape '{_mouthOpenShape}'.");
                if (_openMouthLoudness <= _closedMouthLoudness)
                    problems.Add("Blend Shape Face's Open Mouth Loudness needs to be above its Closed Mouth Loudness.");
            }

            CollectOpenMouthHeightShapeProblems(mesh, _flatMouthShape, "Flat Mouth Shape", problems);
            CollectOpenMouthHeightShapeProblems(mesh, _halfOpenMouthShape, "Half Open Mouth Shape", problems);
        }

        private void CollectOpenMouthHeightShapeProblems(Mesh mesh, string shape, string fieldLabel, List<string> problems)
        {
            if (string.IsNullOrEmpty(shape)) return;
            if (string.IsNullOrEmpty(_mouthOpenShape))
                problems.Add($"Blend Shape Face has a {fieldLabel} and no Mouth Open Shape.");
            if (mesh.GetBlendShapeIndex(shape) < 0)
                problems.Add($"Blend Shape Face: mesh '{mesh.name}' has no blend shape '{shape}'.");
        }

        private void CollectBlinkProblems(Mesh mesh, List<string> problems)
        {
            if (_blinkShapes.Count == 0) problems.Add("Blend Shape Face blinks but lists no Blink Shapes.");
            foreach (string shape in _blinkShapes)
            {
                if (string.IsNullOrEmpty(shape) || mesh.GetBlendShapeIndex(shape) < 0)
                    problems.Add($"Blend Shape Face: mesh '{mesh.name}' has no blend shape '{shape}'.");
            }

            if (_shortestSecondsBetweenBlinks > _longestSecondsBetweenBlinks)
                problems.Add("Blend Shape Face's Shortest Seconds Between Blinks is above its Longest Seconds Between Blinks.");
        }

        private void FindShapes()
        {
            Mesh mesh = _faceRenderer.sharedMesh;
            _mouthOpenShapeIndex = string.IsNullOrEmpty(_mouthOpenShape) ? -1 : mesh.GetBlendShapeIndex(_mouthOpenShape);
            _flatMouthShapeIndex = string.IsNullOrEmpty(_flatMouthShape) ? -1 : mesh.GetBlendShapeIndex(_flatMouthShape);
            _halfOpenMouthShapeIndex = string.IsNullOrEmpty(_halfOpenMouthShape) ? -1 : mesh.GetBlendShapeIndex(_halfOpenMouthShape);
            _blinkShapeIndices.Clear();
            foreach (string shape in _blinkShapes)
            {
                int index = string.IsNullOrEmpty(shape) ? -1 : mesh.GetBlendShapeIndex(shape);
                if (index >= 0) _blinkShapeIndices.Add(index);
            }

            _look = GetComponent<CharacterLook>();
            _hasFoundShapes = true;
        }

        private void RestartBlinking()
        {
            _isBlinking = false;
            _blinksLeft = 0;
            _secondsUntilBlink = SecondsUntilNextBlink();
        }

        private void MoveMouth(float deltaSeconds)
        {
            float target = _look != null && _look.IsSpeaking
                ? Mathf.InverseLerp(_closedMouthLoudness, _openMouthLoudness, _look.VoiceLoudness)
                : 0f;
            _mouthOpenAmount = _mouthSmoothingSeconds > 0f
                ? Mathf.Lerp(_mouthOpenAmount, target, 1f - Mathf.Exp(-deltaSeconds / _mouthSmoothingSeconds))
                : target;
            SetMouthShapeWeights();
        }

        private void SetMouthShapeWeights()
        {
            bool isBelowSmallestHeight = (UsesHalfOpenShape || UsesFlatShape) && _mouthOpenAmount < _smallestOpenMouthHeight;
            float openWeight = _mouthOpenAmount * _openMouthWeight;
            float flatWeight = 0f;
            float halfOpenWeight = 0f;
            if (isBelowSmallestHeight)
            {
                openWeight = 0f;
            }
            else if (UsesHalfOpenShape && _mouthOpenAmount > 0f)
            {
                halfOpenWeight = Mathf.Clamp01(2f * (1f - _mouthOpenAmount)) * _openMouthWeight;
                openWeight = _openMouthWeight;
            }
            else if (UsesFlatShape && _mouthOpenAmount > 0f)
            {
                flatWeight = _openMouthWeight - openWeight;
            }

            _faceRenderer.SetBlendShapeWeight(_mouthOpenShapeIndex, openWeight);
            if (_flatMouthShapeIndex >= 0) _faceRenderer.SetBlendShapeWeight(_flatMouthShapeIndex, flatWeight);
            if (_halfOpenMouthShapeIndex >= 0) _faceRenderer.SetBlendShapeWeight(_halfOpenMouthShapeIndex, halfOpenWeight);
        }

        private void AdvanceBlinking(float deltaSeconds)
        {
            if (_isBlinking)
            {
                _blinkElapsedSeconds += deltaSeconds;
            }
            else
            {
                _secondsUntilBlink -= deltaSeconds;
                if (_secondsUntilBlink > 0f)
                {
                    SetEyesClosedAmount(0f);
                    return;
                }

                _isBlinking = true;
                _blinkElapsedSeconds = -_secondsUntilBlink;
                if (_blinksLeft == 0) _blinksLeft = _random.NextDouble() < _doubleBlinkChance ? 2 : 1;
            }

            if (_blinkElapsedSeconds < _blinkSeconds)
            {
                SetEyesClosedAmount(1f - Mathf.Abs(2f * _blinkElapsedSeconds / _blinkSeconds - 1f));
                return;
            }

            _isBlinking = false;
            _blinksLeft--;
            _secondsUntilBlink = _blinksLeft > 0 ? SecondsBetweenDoubleBlinks : SecondsUntilNextBlink();
            SetEyesClosedAmount(0f);
        }

        private float SecondsUntilNextBlink() =>
            Mathf.Lerp(_shortestSecondsBetweenBlinks, _longestSecondsBetweenBlinks, (float)_random.NextDouble());

        private void SetEyesClosedAmount(float closedAmount)
        {
            foreach (int index in _blinkShapeIndices) _faceRenderer.SetBlendShapeWeight(index, closedAmount * FullBlendShapeWeight);
        }
    }
}