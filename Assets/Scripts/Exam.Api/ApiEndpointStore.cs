using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ExamCards.Exam.Api
{
    /// <summary>
    /// The backend URL the player chose on the device. It overrides the default baked into
    /// <see cref="ExamApiSettings"/>, so a build can reach a backend that wasn't known when it was made.
    /// </summary>
    public static class ApiEndpointStore
    {
        public const string PrefsKey = "examcards.apiBaseUrl";

        /// <summary>The saved URL if it is valid, else the settings' default.</summary>
        public static string Resolve(ExamApiSettings settings) => Resolve(settings.BaseUrl, Saved);

        /// <summary>The saved URL when there is a valid one; null otherwise.</summary>
        public static string Saved
        {
            get
            {
                try
                {
                    var saved = PlayerPrefs.GetString(PrefsKey, null);
                    return ExamApiSettings.TryValidateBaseUrl(saved, out _) ? Normalize(saved) : null;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        public static string Resolve(string defaultUrl, string saved) =>
            string.IsNullOrEmpty(saved) ? defaultUrl : saved;

        /// <summary>Trims the URL and its trailing slashes.</summary>
        public static string Normalize(string url) => url?.Trim().TrimEnd('/');

        /// <summary>Validates and stores the URL; returns false (and the reason) for one that can't be used.</summary>
        public static bool TrySave(string url, out string error)
        {
            if (!ExamApiSettings.TryValidateBaseUrl(url, out error))
                return false;
            PlayerPrefs.SetString(PrefsKey, Normalize(url));
            PlayerPrefs.Save();
            return true;
        }

        /// <summary>Forgets the saved URL, so the default applies again.</summary>
        public static void Reset()
        {
            PlayerPrefs.DeleteKey(PrefsKey);
            PlayerPrefs.Save();
        }

        /// <summary>True for a URL whose host is the device itself, which is never the backend on a phone.</summary>
        public static bool IsLoopback(string url)
        {
            if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri))
                return false;
            return uri.IsLoopback || uri.Host == "localhost";
        }

        /// <summary>Asks the backend for <c>/openapi.json</c>; returns null if it answers, else why it didn't.</summary>
        public static async Task<string> CheckAsync(string url, int timeoutSeconds, CancellationToken cancellationToken,
            IHttpTransport transport = null)
        {
            if (!ExamApiSettings.TryValidateBaseUrl(url, out var error))
                return error;
            transport ??= new UnityWebRequestTransport();
            try
            {
                var response = await transport.SendAsync("GET", Normalize(url) + "/openapi.json", null,
                    Mathf.Max(1, timeoutSeconds), cancellationToken);
                if (response.TransportError != null)
                    return response.TransportError;
                return response.IsSuccess ? null : $"The server answered with status {response.StatusCode}.";
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }
    }
}
