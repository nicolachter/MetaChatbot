using Newtonsoft.Json.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using System.Net.Http.Headers;
using MetaChatbot.Models;

public class Translator
{
    private readonly string apiKey;
    private readonly string url;
    private readonly string detectUrl;
    private readonly HttpClient _client;

    public Translator(string _detectUrl, Company company)
    {
        apiKey = company.GoogleApiKey;
        url = company.GoogleApiUrl;
        detectUrl = _detectUrl;

        // Reusing HttpClient to improve performance and avoid socket exhaustion
        _client = new HttpClient();
        Console.WriteLine("Translator initialized");
    }

    // Method to handle translation
    public async Task<string> TranslateTextAsync(string text, string targetLanguage)
    {
        try
        {
            var values = new Dictionary<string, string>
            {
                { "q", text },
                { "target", targetLanguage },
                { "format", "text" },
                { "key", apiKey }
            };

            var content = new FormUrlEncodedContent(values);
            var response = await _client.PostAsync(url, content);
            string jsonResponse = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"Translation failed: {response.StatusCode} - {jsonResponse}");
                return null; // Return null instead of throwing to prevent breaking the flow
            }

            JObject json = JObject.Parse(jsonResponse);
            string translated = json["data"]?["translations"]?[0]?["translatedText"]?.ToString() ?? "";

            return WebUtility.HtmlDecode(translated);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error during translation: {ex.Message}");
            return null; // Returning null on error
        }
    }

    // Method to detect language of the text
    public async Task<string> DetectLanguageAsync(string text)
    {
        try
        {
            var values = new Dictionary<string, string>
            {
                { "q", text },
                { "key", apiKey }
            };

            var content = new FormUrlEncodedContent(values);
            var response = await _client.PostAsync(detectUrl, content);
            string jsonResponse = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"Language detection failed: {response.StatusCode} - {jsonResponse}");
                return "und"; // Return "und" if language detection fails
            }

            JObject json = JObject.Parse(jsonResponse);
            string detectedLang = json["data"]?["detections"]?[0]?[0]?["language"]?.ToString();

            return detectedLang ?? "und"; // "und" = undefined
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error during language detection: {ex.Message}");
            return "und"; // Return "und" if detection fails
        }
    }

    // Utility method to check if the text is Hebrew
    public static bool IsHebrewText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (char c in text)
        {
            if (char.IsLetter(c) && Regex.IsMatch(c.ToString(), @"\p{IsHebrew}"))
                return true;
        }

        return false;
    }
}
