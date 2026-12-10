using System;
using System.IO;
using UnityEngine;

namespace Game.Features.Settings
{
    /// <summary>Lets the user choose a picture for the profile.</summary>
    public interface IPhotoPicker
    {
        /// <summary>False where no picker exists (the device build without the gallery plugin).</summary>
        bool Available { get; }

        /// <summary>Calls <paramref name="picked"/> with a readable texture, or <paramref name="failed"/> with a message; nothing when the user cancels.</summary>
        void Pick(Action<Texture2D> picked, Action<string> failed);
    }

    /// <summary>The picker in use; tests swap it for a fake.</summary>
    public static class PhotoPickers
    {
        public const string UnavailableMessage = "Thiết bị này chưa hỗ trợ chọn ảnh.";

        /// <summary>Largest side the picker hands back; the upload shrinks it further.</summary>
        public const int LoadMaxSize = 1024;

        public static IPhotoPicker Current { get; set; } = CreateDefault();

        private static IPhotoPicker CreateDefault()
        {
#if UNITY_EDITOR
            return new EditorFilePicker();
#elif NATIVE_GALLERY
            return new NativeGalleryPicker();
#else
            return new UnavailablePicker();
#endif
        }

        private sealed class UnavailablePicker : IPhotoPicker
        {
            public bool Available => false;

            public void Pick(Action<Texture2D> picked, Action<string> failed) => failed(UnavailableMessage);
        }

#if UNITY_EDITOR
        /// <summary>Editor stand-in: a file dialog for a JPEG or PNG.</summary>
        private sealed class EditorFilePicker : IPhotoPicker
        {
            public bool Available => true;

            public void Pick(Action<Texture2D> picked, Action<string> failed)
            {
                string path = UnityEditor.EditorUtility.OpenFilePanel("Chọn ảnh đại diện", string.Empty, "jpg,jpeg,png");
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(File.ReadAllBytes(path)))
                {
                    UnityEngine.Object.DestroyImmediate(texture);
                    failed(ProfilePhoto.UnreadableMessage);
                    return;
                }

                picked(texture);
            }
        }
#endif

#if NATIVE_GALLERY && !UNITY_EDITOR
        /// <summary>Photo library on iOS / Android through the NativeGallery plugin (handles permission and EXIF rotation).</summary>
        private sealed class NativeGalleryPicker : IPhotoPicker
        {
            public bool Available => true;

            public void Pick(Action<Texture2D> picked, Action<string> failed)
            {
                NativeGallery.GetImageFromGallery(path =>
                {
                    if (string.IsNullOrEmpty(path))
                    {
                        return; // cancelled or permission denied
                    }

                    Texture2D texture = NativeGallery.LoadImageAtPath(path, LoadMaxSize, false);
                    if (texture == null)
                    {
                        failed(ProfilePhoto.UnreadableMessage);
                        return;
                    }

                    picked(texture);
                }, "Chọn ảnh đại diện", "image/*");
            }
        }
#endif
    }
}
