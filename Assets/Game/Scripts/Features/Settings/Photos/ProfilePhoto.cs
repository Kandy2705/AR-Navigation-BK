using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace Game.Features.Settings
{
    /// <summary>Shrinks a picked picture for upload and downloads the stored one from its signed link.</summary>
    public static class ProfilePhoto
    {
        public const string UnreadableMessage = "Không đọc được ảnh này.";

        /// <summary>The picture is shown at 104 units (about 330 px on a 3x screen); 512 px keeps it sharp and small.</summary>
        public const int UploadSize = 512;
        public const int JpegQuality = 85;

        /// <summary>Side lengths that fit <paramref name="maxSize"/> keeping the aspect ratio; never upscales.</summary>
        public static Vector2Int FitWithin(int width, int height, int maxSize)
        {
            int longest = Mathf.Max(width, height);
            if (longest <= maxSize)
            {
                return new Vector2Int(width, height);
            }

            float scale = (float)maxSize / longest;
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(width * scale)), Mathf.Max(1, Mathf.RoundToInt(height * scale)));
        }

        /// <summary>A JPEG of <paramref name="source"/> at most <see cref="UploadSize"/> on its longest side (well under the 2 MB limit).</summary>
        public static byte[] PrepareForUpload(Texture2D source)
        {
            Vector2Int size = FitWithin(source.width, source.height, UploadSize);
            RenderTexture target = RenderTexture.GetTemporary(size.x, size.y, 0, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            var scaled = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
            try
            {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                scaled.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                scaled.Apply();
                return scaled.EncodeToJPG(JpegQuality);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Discard(scaled);
            }
        }

        /// <summary>Frees a texture made at runtime (Destroy is refused in edit mode).</summary>
        public static void Discard(Texture texture)
        {
            if (texture == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(texture);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>Downloads the picture at <paramref name="url"/>; <paramref name="done"/> gets null when it fails (expired link, offline).</summary>
        public static IEnumerator Download(string url, Action<Texture2D> done)
        {
            using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(url))
            {
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning("[ProfilePhoto] Could not load the profile picture: " + request.error);
                    done(null);
                    yield break;
                }

                done(DownloadHandlerTexture.GetContent(request));
            }
        }
    }
}
