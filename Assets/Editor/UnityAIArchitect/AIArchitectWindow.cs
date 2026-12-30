using System.Diagnostics;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAIArchitect
{
    /// <summary>
    /// UI Toolkit EditorWindow for generating, validating, and applying AI scene plans.
    /// </summary>
    public class AIArchitectWindow : EditorWindow
    {
        private const string ApiKeyPref = "UnityAIArchitect_ApiKey";
        private const string ProviderPref = "UnityAIArchitect_Provider";

        private TextField _promptField;
        private EnumField _providerField;
        private TextField _apiKeyField;
        private Toggle _mockModeToggle;
        private ScrollView _logScroll;
        private Label _logLabel;
        private Button _applyButton;

        private string _lastRawJson;
        private AIActionPlan _lastValidatedPlan;

        [MenuItem("Tools/AI Architect/Open Window")]
        public static void OpenWindow()
        {
            var window = GetWindow<AIArchitectWindow>();
            window.titleContent = new GUIContent("AI Architect");
            window.minSize = new Vector2(460, 520);
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.style.paddingLeft = 10;
            root.style.paddingRight = 10;
            root.style.paddingTop = 10;
            root.style.paddingBottom = 10;

            var title = new Label("Unity AI Architect (Pass 1)")
            {
                style = { fontSize = 16, unityFontStyleAndWeight = FontStyle.Bold, marginBottom = 8 }
            };
            root.Add(title);

            var savedProvider = (LLMProvider)EditorPrefs.GetInt(ProviderPref, (int)LLMProvider.Gemini);
            _providerField = new EnumField("Provider", savedProvider);
            _providerField.RegisterValueChangedCallback(evt =>
                EditorPrefs.SetInt(ProviderPref, (int)(LLMProvider)evt.newValue));
            root.Add(_providerField);

            _apiKeyField = new TextField("API Key (EditorPrefs)")
            {
                isPasswordField = true,
                value = EditorPrefs.GetString(ApiKeyPref, string.Empty)
            };
            _apiKeyField.RegisterValueChangedCallback(evt =>
                EditorPrefs.SetString(ApiKeyPref, evt.newValue));
            root.Add(_apiKeyField);

            _mockModeToggle = new Toggle("Mock Mode (No API Key Required)")
            {
                value = true,
                style = { marginTop = 4, marginBottom = 8 }
            };
            root.Add(_mockModeToggle);

            root.Add(new Label("Prompt:") { style = { unityFontStyleAndWeight = FontStyle.Bold } });
            _promptField = new TextField
            {
                multiline = true,
                value = "Create a dark ground plane, a green player cube with a Rigidbody, and a red target sphere.",
                style = { height = 80, whiteSpace = WhiteSpace.Normal, marginBottom = 8 }
            };
            root.Add(_promptField);

            var buttonRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 8 } };

            var generateBtn = new Button(OnGeneratePlanClicked) { text = "Generate Plan (Dry Run)", style = { flexGrow = 1 } };
            _applyButton = new Button(OnApplyToSceneClicked) { text = "Apply to Scene", style = { flexGrow = 1 } };
            _applyButton.SetEnabled(false);
            var undoBtn = new Button(OnUndoClicked) { text = "Undo Last Action", style = { flexGrow = 1 } };

            buttonRow.Add(generateBtn);
            buttonRow.Add(_applyButton);
            buttonRow.Add(undoBtn);
            root.Add(buttonRow);

            root.Add(new Label("Execution Log & Raw JSON:") { style = { unityFontStyleAndWeight = FontStyle.Bold } });
            _logScroll = new ScrollView
            {
                style =
                {
                    flexGrow = 1,
                    backgroundColor = new Color(0.12f, 0.12f, 0.12f),
                    paddingLeft = 6,
                    paddingRight = 6,
                    paddingTop = 6,
                    paddingBottom = 6
                }
            };
            _logLabel = new Label("Ready. Click 'Generate Plan (Dry Run)' to test.")
            {
                style = { whiteSpace = WhiteSpace.Normal, color = new Color(0.88f, 0.88f, 0.88f) }
            };
            _logScroll.Add(_logLabel);
            root.Add(_logScroll);
        }

        private async void OnGeneratePlanClicked()
        {
            _applyButton.SetEnabled(false);
            var sw = Stopwatch.StartNew();
            SetLog("Generating plan...");

            try
            {
                var provider = (LLMProvider)_providerField.value;
                _lastRawJson = await LLMClient.GeneratePlanJsonAsync(
                    _promptField.value,
                    provider,
                    _apiKeyField.value,
                    _mockModeToggle.value);

                _lastValidatedPlan = JsonUtility.FromJson<AIActionPlan>(_lastRawJson);
                var report = AIActionExecutor.ValidatePlan(_lastValidatedPlan);
                sw.Stop();

                var summary = $"=== DRY RUN COMPLETE ({sw.ElapsedMilliseconds} ms) ===\n";
                summary += $"Valid: {report.IsValid} | Errors: {report.errors.Count} | Warnings: {report.warnings.Count}\n\n";

                foreach (var e in report.errors) summary += $"[ERROR] {e}\n";
                foreach (var w in report.warnings) summary += $"[WARN] {w}\n";

                summary += $"\n--- Raw JSON ---\n{_lastRawJson}";
                SetLog(summary);

                _applyButton.SetEnabled(report.IsValid);
            }
            catch (System.Exception ex)
            {
                sw.Stop();
                SetLog($"[FATAL] {ex.Message}");
            }
        }

        private void OnApplyToSceneClicked()
        {
            if (_lastValidatedPlan == null) return;

            var sw = Stopwatch.StartNew();
            int count = AIActionExecutor.ExecutePlan(_lastValidatedPlan, out var logs);
            sw.Stop();

            var output = $"=== APPLIED {count} COMMAND(S) ({sw.ElapsedMilliseconds} ms) ===\n";
            output += string.Join("\n", logs);
            output += $"\n\n--- Raw JSON ---\n{_lastRawJson}";
            SetLog(output);
        }

        private void OnUndoClicked()
        {
            Undo.PerformUndo();
            SetLog("Performed Undo. All objects from the last AI group should be rolled back.");
        }

        private void SetLog(string text)
        {
            _logLabel.text = text;
            _logScroll.ScrollTo(_logLabel);
        }
    }
}