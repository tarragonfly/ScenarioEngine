using System;
using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine
{
    public delegate string TranslatedTextLookup(string scenarioId, string textId, string sourceText);

    public partial class ScenarioRunner
    {
        private readonly HashSet<(string ScenarioId, string TextId)> _textsWithLoggedTranslationError =
            new HashSet<(string ScenarioId, string TextId)>();

        public TranslatedTextLookup FindTranslatedText { get; set; }

        internal string FillTranslatedText(string scenarioId, string textId, string sourceText, string filledSourceText)
        {
            if (FindTranslatedText == null || string.IsNullOrEmpty(textId)) return filledSourceText;

            string translatedText;
            try
            {
                translatedText = FindTranslatedText(scenarioId, textId, sourceText);
            }
            catch (Exception exception)
            {
                LogTranslationError(scenarioId, textId, $"FindTranslatedText threw: {exception}");
                return filledSourceText;
            }

            if (string.IsNullOrWhiteSpace(translatedText)) return filledSourceText;
            if (TryFillTranslation(translatedText, sourceText, out string shownText, out string error)) return shownText;
            LogTranslationError(scenarioId, textId, $"\"{translatedText}\": {error}");
            return filledSourceText;
        }

        private bool TryFillTranslation(string translatedText, string sourceText, out string shownText, out string error)
        {
            if (!TryFillPlaceholders(translatedText, out shownText, out error)) return false;
            string unknownVariable = FindUnknownVariableAddedByTranslation(translatedText, sourceText);
            if (unknownVariable == null) return true;
            error = $"The variable '{unknownVariable}' has no value and no known type, and the source text doesn't use it.";
            return false;
        }

        private string FindUnknownVariableAddedByTranslation(string translatedText, string sourceText)
        {
            List<string> translationVariables = FindPlaceholderVariables(translatedText);
            if (translationVariables.Count == 0) return null;
            List<string> sourceVariables = FindPlaceholderVariables(sourceText);
            return translationVariables.Find(key => !Blackboard.Has(key) && GetVariableType(key) == null && !sourceVariables.Contains(key));
        }

        private static List<string> FindPlaceholderVariables(string text)
        {
            List<string> keys = new List<string>();
            if (!ScenarioPlaceholderText.TryParse(text, out ScenarioPlaceholderText parsed, out _)) return keys;
            foreach (ScenarioExpression expression in parsed.Expressions) keys.AddRange(expression.VariableKeys);
            return keys;
        }

        internal void LogTranslationError(string scenarioId, string textId, string problem)
        {
            if (!_textsWithLoggedTranslationError.Add((scenarioId, textId))) return;
            string location = string.IsNullOrEmpty(scenarioId) ? string.Empty : $" in scenario '{scenarioId}'";
            Debug.LogError($"[ScenarioRunner] The translation of text '{textId}'{location} can't be shown, and the source text is shown instead. {problem}", this);
        }
    }
}
