using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAIArchitect
{
    public class AIArchitectWindow : EditorWindow
    {
        private const string ProviderPrefKey = "UnityAIArchitect_Provider";
        private const string ApiKeyPrefKey = "UnityAIArchitect_ApiKey";
        private const string ModelPrefKey = "UnityAIArchitect_Model";
        private const string EndpointPrefKey = "UnityAIArchitect_Endpoint";

        private EnumField _providerField;
        private TextField _apiKeyField;
        private TextField _modelField;
        private TextField _endpointField;
        private Toggle _mockModeToggle;
        private TextField _promptField;
        private Button _generateBtn;
        private Button _applyBtn;
        private Button _undoBtn;
        private TextField _logField;

        private string _lastRawJson = "";
        private AIActionPlan _lastValidatedPlan;

        [MenuItem("Tools/AI Architect/Open Window")]
        public static void ShowWindow()
        {
            var window = GetWindow<AIArchitectWindow>();
            window.titleContent = new GUIContent("AI Architect");
            window.minSize = new Vector2(460, 560);
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.style.paddingTop = 10;
            root.style.paddingBottom = 10;
            root.style.paddingLeft = 10;
            root.style.paddingRight = 10;

            var title = new Label("Unity AI Architect (Pass 2)");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.fontSize = 15;
            title.style.marginBottom = 8;
            root.Add(title);

            var savedProvider = (LLMProvider)EditorPrefs.GetInt(ProviderPrefKey, (int)LLMProvider.Gemini);
            _providerField = new EnumField("Provider", savedProvider);
            _providerField.RegisterValueChangedCallback(evt =>
                EditorPrefs.SetInt(ProviderPrefKey, Convert.ToInt32(evt.newValue)));
            root.Add(_providerField);

            _apiKeyField = new TextField("API Key (EditorPrefs)")
            {
                value = EditorPrefs.GetString(ApiKeyPrefKey, ""),
                isPasswordField = true
            };
            _apiKeyField.RegisterValueChangedCallback(evt => EditorPrefs.SetString(ApiKeyPrefKey, evt.newValue));
            root.Add(_apiKeyField);

            _modelField = new TextField("Model Name (Optional)")
            {
                value = EditorPrefs.GetString(ModelPrefKey, "")
            };
            _modelField.RegisterValueChangedCallback(evt => EditorPrefs.SetString(ModelPrefKey, evt.newValue));
            root.Add(_modelField);

            _endpointField = new TextField("Custom Endpoint (Optional)")
            {
                value = EditorPrefs.GetString(EndpointPrefKey, "")
            };
            _endpointField.RegisterValueChangedCallback(evt => EditorPrefs.SetString(EndpointPrefKey, evt.newValue));
            root.Add(_endpointField);

            _mockModeToggle = new Toggle("Mock Mode (No API Key Required)") { value = true };
            _mockModeToggle.style.marginTop = 4;
            _mockModeToggle.style.marginBottom = 6;
            root.Add(_mockModeToggle);

            var promptLabel = new Label("Prompt:");
            promptLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            root.Add(promptLabel);

            _promptField = new TextField
            {
                multiline = true,
                value = "Create a dark ground plane, a green player cube with a Rigidbody, and a red target sphere."
            };
            _promptField.style.minHeight = 70;
            _promptField.style.whiteSpace = WhiteSpace.Normal;
            _promptField.style.marginBottom = 8;
            root.Add(_promptField);

            var btnRow = new VisualElement();
            btnRow.style.flexDirection = FlexDirection.Row;
            btnRow.style.marginBottom = 8;

            _generateBtn = new Button(OnGenerateClicked) { text = "Generate Plan (Dry Run)" };
            _generateBtn.style.flexGrow = 1;
            btnRow.Add(_generateBtn);

            _applyBtn = new Button(OnApplyClicked) { text = "Apply to Scene" };
            _applyBtn.style.flexGrow = 1;
            _applyBtn.SetEnabled(false);
            btnRow.Add(_applyBtn);

            _undoBtn = new Button(OnUndoClicked) { text = "Undo Last Action" };
            _undoBtn.style.flexGrow = 1;
            btnRow.Add(_undoBtn);

            root.Add(btnRow);

            var logLabel = new Label("Execution Log & Raw JSON:");
            logLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            root.Add(logLabel);

            _logField = new TextField { multiline = true, isReadOnly = true };
            _logField.style.flexGrow = 1;
            _logField.style.whiteSpace = WhiteSpace.Normal;
            root.Add(_logField);
        }

        private async void OnGenerateClicked()
        {
            _generateBtn.SetEnabled(false);
            _applyBtn.SetEnabled(false);
            _lastValidatedPlan = null;
            _logField.value = "Generating plan...";

            try
            {
                var provider = (LLMProvider)_providerField.value;
                _lastRawJson = await LLMClient.GeneratePlanJsonAsync(
                    _promptField.value,
                    provider,
                    _apiKeyField.value,
                    _mockModeToggle.value,
                    _endpointField.value,
                    _modelField.value
                );

                var plan = JsonUtility.FromJson<AIActionPlan>(_lastRawJson);
                if (plan == null)
                {
                    _logField.value = $"=== VALIDATION FAILED ===\nCould not parse AIActionPlan JSON.\n\n--- Raw JSON ---\n{_lastRawJson}";
                    return;
                }

                var report = AIActionExecutor.ValidatePlan(plan);
                if (report.IsValid)
                {
                    _lastValidatedPlan = plan;
                    _logField.value = $"=== DRY RUN VALID ===\n{report}\n\n--- Raw JSON ---\n{_lastRawJson}";
                    _applyBtn.SetEnabled(true);
                }
                else
                {
                    _logField.value = $"=== VALIDATION FAILED ===\n{report}\n\n--- Raw JSON ---\n{_lastRawJson}";
                }
            }
            catch (Exception ex)
            {
                _logField.value = $"[FATAL] {ex.Message}";
            }
            finally
            {
                _generateBtn.SetEnabled(true);
            }
        }

        private void OnApplyClicked()
        {
            if (_lastValidatedPlan == null) return;

            AIActionExecutor.ExecutePlan(_lastValidatedPlan, out List<string> logs);
            string logText = logs != null && logs.Count > 0 ? string.Join("\n", logs) : "[OK] Plan executed.";
            _logField.value = $"{logText}\n\n--- Raw JSON ---\n{_lastRawJson}";
            _applyBtn.SetEnabled(false);
        }

        private void OnUndoClicked()
        {
            Undo.PerformUndo();
            _logField.value = "[OK] Performed Undo.\n\n" + _logField.value;
        }
    }
}