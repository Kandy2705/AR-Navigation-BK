using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Game.Features.Settings;
using UnityEngine;

namespace Game.Features.Auth
{
    /// <summary>
    /// The profile picture chosen on the register form. Creating an account does not sign the user in, so the
    /// picture waits on the device (one JPEG per email) and is uploaded right after that account's first login.
    /// Without a picture the account keeps the default one.
    /// </summary>
    public sealed class PendingAvatar
    {
        private readonly string folder;
        private readonly Func<IAccountApi> api;

        /// <param name="folder">Where the pictures wait; tests pass a temporary folder.</param>
        /// <param name="api">The upload API; defaults to <see cref="AccountServices.Api"/> at call time.</param>
        public PendingAvatar(string folder = null, Func<IAccountApi> api = null)
        {
            this.folder = folder ?? Path.Combine(Application.persistentDataPath, "pending_avatars");
            this.api = api ?? (() => AccountServices.Api);
        }

        public static PendingAvatar Default { get; set; } = new PendingAvatar();

        public bool Has(string email)
        {
            return File.Exists(PathFor(email));
        }

        /// <summary>Keeps the picture for <paramref name="email"/>; an empty picture forgets any kept one.</summary>
        public void Save(string email, byte[] jpeg)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                return;
            }

            if (jpeg == null || jpeg.Length == 0)
            {
                Forget(email);
                return;
            }

            Directory.CreateDirectory(folder);
            File.WriteAllBytes(PathFor(email), jpeg);
        }

        public void Forget(string email)
        {
            string path = PathFor(email);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// Uploads the kept picture of a user who has just signed in. It is removed once the server has it; a failed
        /// upload keeps it for the next login.
        /// </summary>
        public void UploadAfterLogin(string email, Action<string> uploadedUrl = null)
        {
            string path = PathFor(email);
            if (!File.Exists(path))
            {
                return;
            }

            byte[] jpeg;
            try
            {
                jpeg = File.ReadAllBytes(path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[PendingAvatar] Could not read the kept picture: " + ex.Message);
                return;
            }

            api().UploadAvatar(
                jpeg,
                fromServer =>
                {
                    Forget(email);
                    string url = fromServer?.avatarUrl;
                    AccountSession.UpdateCachedAvatar(url);
                    uploadedUrl?.Invoke(url);
                },
                reason => Debug.LogWarning("[PendingAvatar] Upload failed, trying again at the next login: " + reason));
        }

        private string PathFor(string email)
        {
            string key = (email ?? string.Empty).Trim().ToLowerInvariant();
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                var name = new StringBuilder(32);
                for (int i = 0; i < 16; i++)
                {
                    name.Append(hash[i].ToString("x2"));
                }

                return Path.Combine(folder, name + ".jpg");
            }
        }
    }
}
