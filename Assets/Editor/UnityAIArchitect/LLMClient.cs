using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace UnityAIArchitect
{
    public enum LLMProvider
    {
        Gemini,
        OpenAICompatible,
        OllamaLocal
    }

    /// <summary>
    /// Handles prompt serialization, LLM API requests, markdown fence stripping, and Mock Mode.
    /// </summary>
    public static class LLMClient
    {
        private const string SystemPrompt =
            "You are a Unity Editor scene architect. Respond ONLY with valid JSON matching this schema:\n" +
            "{ \"commands\": [ { \"type\": \"create_primitive|add_component|set_transform|create_script|attach_script\", " +
            "\"name\": \"string\", \"primitiveType\": \"Cube|Sphere|Plane|Cylinder|Capsule\", " +
            "\"position\": [0,0,0], \"rotation\": [0,0,0], \"scale\": [1,1,1], \"colorHex\": \"#FFFFFF\", " +
            "\"targetName\": \"string\", \"componentType\": \"string\", \"scriptName\": \"string\", \"code\": \"string\" } ] }\n" +
            "Do not include markdown, explanations, or arbitrary code outside create_script. All scripts must inherit MonoBehaviour and never use System.IO or UnityEditor.";

        /// <summary>
        /// Generates a raw JSON plan from either Mock Mode or the selected LLM provider.
        /// </summary>
        public static async Task<string> GeneratePlanJsonAsync(
            string userPrompt,
            LLMProvider provider,
            string apiKey,
            bool mockMode,
            string customEndpoint = "")
        {
            if (mockMode)
            {
                await Task.Delay(250);
                return GetMockPlanJson();
            }

            if (provider != LLMProvider.OllamaLocal && string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("API Key is missing. Enter a key or enable Mock Mode.");
            }

            string rawResponse = await SendRequestAsync(userPrompt, provider, apiKey, customEndpoint);
            return StripMarkdownFences(rawResponse);
        }

        private static string GetMockPlanJson()
        {
            return @"{
  ""commands"": [
    {
      ""type"": ""create_primitive"",
      ""name"": ""GroundPlane"",
      ""primitiveType"": ""Plane"",
      ""position"": [0, 0, 0],
      ""scale"": [2, 1, 2],
      ""colorHex"": ""#3B4252""
    },
    {
      ""type"": ""create_primitive"",
      ""name"": ""PlayerCube"",
      ""primitiveType"": ""Cube"",
      ""position"": [0, 1, 0],
      ""scale"": [1, 1, 1],
      ""colorHex"": ""#4CAF50""
    },
    {
      ""type"": ""create_primitive"",
      ""name"": ""TargetSphere"",
      ""primitiveType"": ""Sphere"",
      ""position"": [3, 0.75, 2],
      ""scale"": [1.2, 1.2, 1.2],
      ""colorHex"": ""#E06C75""
    },
    {
      ""type"": ""add_component"",
      ""targetName"": ""PlayerCube"",
      ""componentType"": ""Rigidbody""
    }
  ]
}";
        }

        private static async Task<string> SendRequestAsync(
            string userPrompt,
            LLMProvider provider,
            string apiKey,
            string customEndpoint)
        {
            string url;
            string payload;

            switch (provider)
            {
                case LLMProvider.Gemini:
                    url = $"https://generativelanguage.googleapis.com/v1beta/models/gemini-2.0-flash:generateContent?key={apiKey}";
                    payload = JsonUtility.ToJson(new GeminiRequest
                    {
                        systemInstruction = new GeminiContent { parts = new[] { new GeminiPart { text = SystemPrompt } } },
                        contents = new[] { new GeminiContent { parts = new[] { new GeminiPart { text = userPrompt } } } }
                    });
                    break;

                case LLMProvider.OllamaLocal:
                    url = string.IsNullOrWhiteSpace(customEndpoint) ? "http://localhost:11434/api/generate" : customEndpoint;
                    payload = $"{{\"model\":\"llama3\",\"prompt\":\"{EscapeJson(SystemPrompt + "\n\nUser: " + userPrompt)}\",\"stream\":false}}";
                    break;

                case LLMProvider.OpenAICompatible:
                default:
                    url = string.IsNullOrWhiteSpace(customEndpoint) ? "https://api.openai.com/v1/chat/completions" : customEndpoint;
                    payload = $"{{\"model\":\"gpt-4o-mini\",\"messages\":[{{\"role\":\"system\",\"content\":\"{EscapeJson(SystemPrompt)}\"}},{{\"role\":\"user\",\"content\":\"{EscapeJson(userPrompt)}\"}}]}}";
                    break;
            }

            using var request = new UnityWebRequest(url, "POST");
            byte[] bodyRaw = Encoding.UTF8.GetBytes(payload);
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");

            if (provider == LLMProvider.OpenAICompatible && !string.IsNullOrWhiteSpace(apiKey))
            {
                request.SetRequestHeader("Authorization", $"Bearer {apiKey}");
            }

            var operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                await Task.Yield();
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new Exception($"LLM Request Failed ({request.responseCode}): {request.error}\n{request.downloadHandler.text}");
            }

            return ExtractTextFromProviderResponse(provider, request.downloadHandler.text);
        }

        private static string ExtractTextFromProviderResponse(LLMProvider provider, string json)
        {
            if (provider == LLMProvider.Gemini)
            {
                var parsed = JsonUtility.FromJson<GeminiResponse>(json);
                if (parsed?.candidates != null && parsed.candidates.Length > 0)
                {
                    return parsed.candidates[0].content.parts[0].text;
                }
            }
            return json;
        }

        /// <summary>
        /// Strips ```json ... ``` markdown code fences if the LLM wraps its JSON output.
        /// </summary>
        public static string StripMarkdownFences(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            string cleaned = input.Trim();
            cleaned = Regex.Replace(cleaned, @"^```(?:json)?\s*", "", RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(cleaned, @"\s*```$", "");
            return cleaned.Trim();
        }

        private static string EscapeJson(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");
        }

        [Serializable] private class GeminiRequest { public GeminiContent systemInstruction; public GeminiContent[] contents; }
        [Serializable] private class GeminiContent { public GeminiPart[] parts; }
        [Serializable] private class GeminiPart { public string text; }
        [Serializable] private class GeminiResponse { public GeminiCandidate[] candidates; }
        [Serializable] private class GeminiCandidate { public GeminiContent content; }
    }
}