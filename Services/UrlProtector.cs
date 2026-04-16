using MetaChatbot.Models;
using System;
using System.Collections.Generic;
using System.Linq; // Ensure Linq is imported
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using WhatsAppChatbot.Controllers;
using WhatsAppChatbot.Settings;
using static System.Runtime.InteropServices.JavaScript.JSType;

public class UrlProtector
{
    // Regex to match URLs
    private static readonly Regex _urlRegex = new Regex(@"https?://[^\s\)""']+", RegexOptions.Compiled);

    // List of URLs to be excluded from replacement, more can be added as needed
    private readonly List<string> _excludedUrls;

    public UrlProtector(Company company)
    {
        _excludedUrls = company.ExcludedUrls;
    }

    // Method to protect URLs and extract product names and prices
    public (string protectedText, List<string> urls) ProtectUrls(string input)
    {
        var urls = new List<string>();
        int count = 0;

        string result = _urlRegex.Replace(input, match =>
        {
            string url = match.Value.Trim(); // Trim whitespace from the URL

            // Normalize URL (e.g., remove trailing slashes for comparison)
            url = NormalizeUrl(url);

            urls.Add(url);
            return $"##URL{count++}##"; // Replace with placeholder
        });

        return (result, urls);
    }

    // Method to restore URLs based on product details (name, price, category)
    public string RestoreUrls(string input, List<string> urls)
    {
        for (int i = 0; i < urls.Count; i++)
        {
            string originalUrl = urls[i];
            string trailing = "";

            // Match if originalUrl ends with '>' followed by any character
            Match match = Regex.Match(originalUrl, @">(.)$");
            if (match.Success)
            {
                originalUrl = originalUrl.Substring(0, originalUrl.Length - 2); // Remove last 2 characters (">*")
                trailing = ">" + match.Groups[1].Value;
            }

            string normalizedUrl = NormalizeUrl(originalUrl);
            bool isProtected = false;

            // Manual loop to compare normalized URL with normalized protected list
            foreach (var excluded in _excludedUrls)
            {
                string normalizedExcluded = NormalizeUrl(excluded);
                if (normalizedUrl == normalizedExcluded)
                {
                    isProtected = true;
                    break;
                }
            }

            if (isProtected)
            {
                // Restore original (with trailing > if needed)
                input = input.Replace($"##URL{i}##", urls[i]);
                continue;
            }

            // Otherwise: try to match product and restore
            string matchedProduct = FindMatchingProduct(originalUrl);
            input = input.Replace($"##URL{i}##", matchedProduct + trailing);
        }

        return input;
    }

    // Helper function to find the matching product by comparing the URL with product details
    private string FindMatchingProduct(string url)
    {
        // First, check for exact matches by product link
        foreach (var product in MetaController.productList) // Use WhatsAppController's productList
        {
            if (url.Contains(product.Link)) // Match by URL link
            {
                return product.Link; // Return the correct URL
            }
        }

        // If no exact match, find the closest match using Levenshtein distance
        string closestMatch = MetaController.productList
            .OrderBy(product => GetLevenshteinDistance(url, product.Link)) // Find closest match by link
            .FirstOrDefault()?.Link;

        return closestMatch ?? url; // Return the closest match or original URL if no match is found
    }

    // Levenshtein distance function to compute the similarity between two strings
    private int GetLevenshteinDistance(string source, string target)
    {
        int[,] distance = new int[source.Length + 1, target.Length + 1];

        for (int i = 0; i <= source.Length; distance[i, 0] = i++) ;
        for (int j = 0; j <= target.Length; distance[0, j] = j++) ;

        for (int i = 1; i <= source.Length; i++)
        {
            for (int j = 1; j <= target.Length; j++)
            {
                int cost = (source[i - 1] == target[j - 1]) ? 0 : 1;

                distance[i, j] = new[]
                {
                    distance[i - 1, j] + 1,    // Deletion
                    distance[i, j - 1] + 1,    // Insertion
                    distance[i - 1, j - 1] + cost // Substitution
                }.Min();
            }
        }

        return distance[source.Length, target.Length];
    }

    // Normalize URL (e.g., remove trailing slashes for comparison)
    private static string NormalizeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return "";

        // Trim leading/trailing whitespace
        url = url.Trim();

        // Remove trailing non-URL-safe characters (e.g. .,!?;>) until a valid one is hit
        url = Regex.Replace(url, @"[.,!?;>]+(?=[^a-zA-Z0-9\/\?#=&%]*$)", "");

        if (!url.EndsWith("/"))
        {
            url += "/";
        }
        return url.ToLower(); // Make the comparison case-insensitive
    }
}
