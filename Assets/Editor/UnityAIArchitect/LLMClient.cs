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

    public static class LLMClient
    {
        private const string SystemPrompt =
            "You are a Unity Editor scene architect. Respond ONLY with valid JSON matching this schema:\n" +
            "{ \"commands\": [ { \"type\": \"create_primitive|add_component|set_transform|create_script|attach_script\", " +
            "\"name\": \"string\", \"primitiveType\": \"Cube|Sphere|Plane|Cylinder|Capsule\", " +
            "\"position\": [0,0,0], \"rotation\": [0,0,0], \"scale\": [1,1,1], \"colorHex\": \"#FFFFFF\", " +
            "\"targetName\": \"string\", \"componentType\": \"string\", \"scriptName\": \"string\", \"code\": \"string\" } ] }\n" +
            "Do not include markdown, explanations, or arbitrary code outside create_script. All scripts must inherit MonoBehaviour and never use System.IO or UnityEditor.";

        public static async Task<string> GeneratePlanJsonAsync(
            string userPrompt,
            LLMProvider provider,
            string apiKey,
            bool mockMode,
            string customEndpoint = "",
            string modelName = "")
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

            string rawResponse = await SendRequestAsync(userPrompt, provider, apiKey, customEndpoint, modelName);
            string stripped = StripMarkdownFences(rawResponse);
            return ExtractJsonObject(stripped);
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
            string customEndpoint,
            string modelName)
        {
            string url;
            string payload;

            switch (provider)
            {
                case LLMProvider.Gemini:
                    string geminiModel = string.IsNullOrWhiteSpace(modelName) ? "gemini-3.5-flash-lite" : modelName.Trim();
                    url = string.IsNullOrWhiteSpace(customEndpoint)
                        ? $"https://generativelanguage.googleapis.com/v1beta/models/{geminiModel}:generateContent?key={apiKey}"
                        : customEndpoint.Trim();
                    payload = JsonUtility.ToJson(new GeminiRequest
                    {
                        systemInstruction = new GeminiContent { parts = new[] { new GeminiPart { text = SystemPrompt } } },
                        contents = new[] { new GeminiContent { parts = new[] { new GeminiPart { text = userPrompt } } } }
                    });
                    break;

                case LLMProvider.OllamaLocal:
                    string ollamaModel = string.IsNullOrWhiteSpace(modelName) ? "llama3.2" : modelName.Trim();
                    url = string.IsNullOrWhiteSpace(customEndpoint) ? "http://localhost:11434/api/generate" : customEndpoint.Trim();
                    payload = $"{{\"model\":\"{EscapeJson(ollamaModel)}\",\"prompt\":\"{EscapeJson(SystemPrompt + "\n\nUser: " + userPrompt)}\",\"stream\":false}}";
                    break;

                case LLMProvider.OpenAICompatible:
                default:
                    string oaiModel = string.IsNullOrWhiteSpace(modelName) ? "gpt-4o-mini" : modelName.Trim();
                    url = string.IsNullOrWhiteSpace(customEndpoint) ? "https://api.openai.com/v1/chat/completions" : customEndpoint.Trim();
                    payload = $"{{\"model\":\"{EscapeJson(oaiModel)}\",\"messages\":[{{\"role\":\"system\",\"content\":\"{EscapeJson(SystemPrompt)}\"}},{{\"role\":\"user\",\"content\":\"{EscapeJson(userPrompt)}\"}}]}}";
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
                string hint = request.responseCode == 404
                    ? "\n[Hint] Check your 'Model Name' or 'Custom Endpoint' field."
                    : "";
                throw new Exception($"LLM Request Failed ({request.responseCode}): {request.error}\n{request.downloadHandler.text}{hint}");
            }

            return ExtractTextFromProviderResponse(provider, request.downloadHandler.text);
        }

        private static string ExtractTextFromProviderResponse(LLMProvider provider, string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new Exception("Empty response body from LLM provider.");

            switch (provider)
            {
                case LLMProvider.Gemini:
                    var gemini = JsonUtility.FromJson<GeminiResponse>(json);
                    if (gemini != null &&
                        gemini.candidates != null &&
                        gemini.candidates.Length > 0 &&
                        gemini.candidates[0].content != null &&
                        gemini.candidates[0].content.parts != null &&
                        gemini.candidates[0].content.parts.Length > 0)
                    {
                        return gemini.candidates[0].content.parts[0].text;
                    }
                    throw new Exception("Gemini response did not contain candidate text parts.");

                case LLMProvider.OllamaLocal:
                    var ollama = JsonUtility.FromJson<OllamaResponse>(json);
                    if (ollama != null && !string.IsNullOrWhiteSpace(ollama.response))
                    {
                        return ollama.response;
                    }
                    throw new Exception("Ollama response did not contain a 'response' field.");

                case LLMProvider.OpenAICompatible:
                    var oai = JsonUtility.FromJson<OpenAIResponse>(json);
                    if (oai != null &&
                        oai.choices != null &&
                        oai.choices.Length > 0 &&
                        oai.choices[0].message != null &&
                        !string.IsNullOrWhiteSpace(oai.choices[0].message.content))
                    {
                        return oai.choices[0].message.content;
                    }
                    throw new Exception("OpenAI-compatible response did not contain choices[0].message.content.");

                default:
                    return json;
            }
        }

        public static string StripMarkdownFences(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            string cleaned = input.Trim();
            cleaned = Regex.Replace(cleaned, @"^```(?:json)?\s*", "", RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(cleaned, @"\s*```$", "");
            return cleaned.Trim();
        }

        public static string ExtractJsonObject(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            int start = input.IndexOf('{');
            int end = input.LastIndexOf('}');
            if (start >= 0 && end > start)
            {
                return input.Substring(start, end - start + 1);
            }
            return input.Trim();
        }

        private static string EscapeJson(string s)
        {
            return s
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\n", "\\n")
                .Replace("\r", "");
        }
    }

    [Serializable] public class GeminiRequest { public GeminiContent systemInstruction; public GeminiContent[] contents; }
    [Serializable] public class GeminiContent { public GeminiPart[] parts; }
    [Serializable] public class GeminiPart { public string text; }
    [Serializable] public class GeminiResponse { public GeminiCandidate[] candidates; }
    [Serializable] public class GeminiCandidate { public GeminiContent content; }

    [Serializable] public class OllamaResponse { public string response; }

    [Serializable] public class OpenAIResponse { public OpenAIChoice[] choices; }
    [Serializable] public class OpenAIChoice { public OpenAIMessage message; }
    [Serializable] public class OpenAIMessage { public string content; }
}