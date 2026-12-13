using System;
using UnityEngine;

namespace Game.Features.Settings
{
    /// <summary>
    /// Contact details of the support team. Shown on the "Liên hệ" page, where tapping the address opens a map,
    /// the phone opens the dialer and the email opens the mail app.
    /// </summary>
    public static class ContactInfo
    {
        public const string Address = "Trường đại học Bách Khoa TP.HCM";
        public const string Phone = "0865 127 514";
        public const string Email = "man.ngoman2705@gmail.com";

        /// <summary>Opens a URL; replaced in tests so no mail app is launched.</summary>
        public static Action<string> OpenUrl { get; set; } = Application.OpenURL;

        public static string MailUrl => "mailto:" + Email;

        /// <summary>"tel:0865127514": opens the phone's dialer with the number filled in.</summary>
        public static string PhoneUrl => "tel:" + DialDigits(Phone);

        /// <summary>
        /// Opens the address in a map app. On Android a "geo:" link lets the user pick Google Maps or another map
        /// app; elsewhere (iOS, editor) the Google Maps link opens the app when installed, otherwise the browser.
        /// </summary>
        public static string MapsUrl => MapsUrlFor(Application.platform == RuntimePlatform.Android);

        public static string MapsUrlFor(bool android)
        {
            string query = Uri.EscapeDataString(Address);
            return android
                ? "geo:0,0?q=" + query
                : "https://www.google.com/maps/search/?api=1&query=" + query;
        }

        /// <summary>Keeps the digits and a leading "+" ("0865 127 514" → "0865127514").</summary>
        public static string DialDigits(string phone)
        {
            if (string.IsNullOrEmpty(phone))
            {
                return string.Empty;
            }

            var digits = new System.Text.StringBuilder(phone.Length);
            foreach (char c in phone)
            {
                if (char.IsDigit(c) || (c == '+' && digits.Length == 0))
                {
                    digits.Append(c);
                }
            }

            return digits.ToString();
        }
    }
}
