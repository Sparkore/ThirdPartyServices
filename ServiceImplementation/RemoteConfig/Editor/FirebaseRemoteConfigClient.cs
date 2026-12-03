namespace ServiceImplementation.FireBaseRemoteConfig.Editor
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Text;
    using System.Threading.Tasks;
    using Google.Apis.Auth.OAuth2;
    using Newtonsoft.Json.Linq;
    using UnityEditor;
    using UnityEngine;

    /// <summary>Who the Remote Config tools act as.</summary>
    public enum FirebaseSignIn
    {
        /// <summary>The person's own Google account, through the Google Cloud CLI.</summary>
        GoogleAccount,

        /// <summary>A service-account JSON key file (e.g. for a build machine).</summary>
        ServiceAccountKey,
    }

    /// <summary>
    /// Reads and publishes a Firebase project's Remote Config template through the Firebase Remote Config REST API
    /// (firebaseremoteconfig.googleapis.com/v1/projects/{id}/remoteConfig), signed in as <see cref="SignIn"/> says.
    /// That account needs the "Firebase Remote Config Admin" role on the project. The choice and the key file's path are kept per machine in
    /// the editor preferences, never in the project. A publish sends the ETag of the template it was based on, so it fails instead of
    /// overwriting a newer one.
    /// </summary>
    public static class FirebaseRemoteConfigClient
    {
        private const string SignInPref = "GDK.FirebaseRemoteConfig.SignIn";

        /// <summary>This machine's sign-in choice; the person's own Google account unless changed.</summary>
        public static FirebaseSignIn SignIn
        {
            get => (FirebaseSignIn)EditorPrefs.GetInt(SignInPref, (int)FirebaseSignIn.GoogleAccount);
            set => EditorPrefs.SetInt(SignInPref, (int)value);
        }

        private const string KeyPathPref = "GDK.FirebaseRemoteConfig.ServiceAccountKeyPath";
        private const string Scope       = "https://www.googleapis.com/auth/firebase.remoteconfig";
        private const string ApiRoot     = "https://firebaseremoteconfig.googleapis.com/v1/projects/";

        /// <summary>Path of this machine's service-account JSON key; empty when none is set.</summary>
        public static string KeyPath
        {
            get => EditorPrefs.GetString(KeyPathPref, string.Empty);
            set
            {
                if (string.IsNullOrEmpty(value)) EditorPrefs.DeleteKey(KeyPathPref);
                else EditorPrefs.SetString(KeyPathPref, value);
            }
        }

        public static bool HasKey => !string.IsNullOrEmpty(KeyPath) && File.Exists(KeyPath);

        /// <summary>The service account's e-mail, read from the key file (to show which account is used); null when unreadable.</summary>
        public static string KeyAccount()
        {
            try
            {
                return HasKey ? JObject.Parse(File.ReadAllText(KeyPath))["client_email"]?.ToString() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The Firebase project id of this game, read from its google-services.json (Android config file); null when there is none.</summary>
        public static string FindProjectId()
        {
            var paths = AssetDatabase.FindAssets("google-services")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith("google-services.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path.Length);
            foreach (var path in paths)
            {
                try
                {
                    var id = JObject.Parse(File.ReadAllText(path))["project_info"]?["project_id"]?.ToString();
                    if (!string.IsNullOrEmpty(id)) return id;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[RemoteConfig] Could not read the project id from {path}: {e.Message}");
                }
            }

            return null;
        }

        /// <summary>The live template and its ETag (needed to publish a change based on it).</summary>
        public static async Task<(JObject template, string etag)> GetTemplateAsync(string projectId)
        {
            using var client   = await CreateClientAsync(projectId);
            using var response = await client.GetAsync(ApiRoot + projectId + "/remoteConfig");
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(Describe(response.StatusCode, body));

            var etag = response.Headers.ETag?.Tag ?? (response.Headers.TryGetValues("ETag", out var values) ? values.FirstOrDefault() : null);
            return (JObject.Parse(body), etag);
        }

        /// <summary>
        /// Publishes <paramref name="template"/> as the new live template. Fails with a conflict when someone published since
        /// <paramref name="etag"/> was read. Returns the new version number.
        /// </summary>
        public static async Task<string> PublishAsync(string projectId, JObject template, string etag)
        {
            // Without the ETag Firebase cannot tell that someone published in between, and the publish would overwrite their change.
            if (string.IsNullOrEmpty(etag)) throw new InvalidOperationException("The loaded version has no ETag. Load from Firebase again.");

            var body = (JObject)template.DeepClone();
            body.Remove("version");   // set by Firebase

            using var client  = await CreateClientAsync(projectId);
            using var request = new HttpRequestMessage(HttpMethod.Put, ApiRoot + projectId + "/remoteConfig")
            {
                Content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("If-Match", etag);
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(Describe(response.StatusCode, text));

            return JObject.Parse(text)["version"]?["versionNumber"]?.ToString();
        }

        private static async Task<string> GetKeyTokenAsync()
        {
            if (!HasKey) throw new InvalidOperationException("No service-account key on this machine: choose the JSON key file first.");
            var credential = GoogleCredential.FromFile(KeyPath).CreateScoped(Scope);
            return await ((ITokenAccess)credential).GetAccessTokenForRequestAsync();
        }

        private static async Task<HttpClient> CreateClientAsync(string projectId)
        {
            var asPerson = SignIn == FirebaseSignIn.GoogleAccount;
            var token    = asPerson ? await GcloudCli.GetAccessTokenAsync() : await GetKeyTokenAsync();
            var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
            {
                Timeout = TimeSpan.FromSeconds(30),
            };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
            // A person's token belongs to the CLI's own project: say which project the call is for, or Firebase refuses it.
            if (asPerson) client.DefaultRequestHeaders.Add("x-goog-user-project", projectId);
            return client;
        }

        // Turns the API's error into a sentence that says what to fix.
        private static string Describe(HttpStatusCode status, string body)
        {
            string message;
            try
            {
                message = JObject.Parse(body)["error"]?["message"]?.ToString();
            }
            catch (Exception)
            {
                message = null;
            }

            message ??= body;
            return status switch
            {
                HttpStatusCode.Unauthorized => $"The sign-in was refused (401). Sign in again or check the key file. {message}",
                HttpStatusCode.Forbidden    => $"The signed-in account has no access (403). Give it the role \"Firebase Remote Config Admin\" on the project. {message}",
                HttpStatusCode.PreconditionFailed => "Someone published a newer version since you loaded it (412). Load from Firebase again, then redo the change.",
                _ => $"{(int)status} {status}: {message}",
            };
        }
    }
}
