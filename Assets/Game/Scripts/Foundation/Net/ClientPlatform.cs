using UnityEngine;

namespace Game.Foundation.Net
{
    /// <summary>The "platform" value the backend expects: Android, iOS, Editor or Other.</summary>
    public static class ClientPlatform
    {
        public const string Android = "Android";
        public const string Ios = "iOS";
        public const string Editor = "Editor";
        public const string Other = "Other";

        public static string Current => From(Application.platform);

        public static string From(RuntimePlatform platform)
        {
            switch (platform)
            {
                case RuntimePlatform.Android:
                    return Android;
                case RuntimePlatform.IPhonePlayer:
                    return Ios;
                case RuntimePlatform.OSXEditor:
                case RuntimePlatform.WindowsEditor:
                case RuntimePlatform.LinuxEditor:
                    return Editor;
                default:
                    return Other;
            }
        }
    }
}
