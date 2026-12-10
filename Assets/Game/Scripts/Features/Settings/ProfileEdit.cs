using System;
using System.Globalization;
using Game.Features.Auth;

namespace Game.Features.Settings
{
    /// <summary>The fields the profile screen can change; the backend's users/update-customer takes the same four.</summary>
    public sealed class ProfileUpdate
    {
        public string Name = string.Empty;
        public string Phone = string.Empty;
        public string Gender = string.Empty;
        public DateTime? Birthday;

        public bool SameAs(ProfileUpdate other)
        {
            return other != null
                   && Name == other.Name
                   && Phone == other.Phone
                   && Gender == other.Gender
                   && Birthday?.Date == other.Birthday?.Date;
        }
    }

    /// <summary>Checks the edited profile before it is sent (same rules as registration, plus a phone number shape).</summary>
    public static class ProfileEdit
    {
        public const string NameMessage = RegisterUI.NameMessage;
        public const string PhoneMessage = RegisterUI.PhoneMessage;
        public const string InvalidPhoneMessage = "Số điện thoại không hợp lệ";
        public const string GenderMessage = RegisterUI.GenderMessage;
        public const string BirthdayMessage = RegisterUI.BirthdayMessage;
        public const string FutureBirthdayMessage = "Ngày sinh không hợp lệ";

        /// <summary>Null when <paramref name="update"/> can be saved, otherwise the message to show.</summary>
        public static string Validate(ProfileUpdate update, DateTime today)
        {
            if (string.IsNullOrWhiteSpace(update.Name)) return NameMessage;
            if (string.IsNullOrWhiteSpace(update.Phone)) return PhoneMessage;
            if (!IsPhone(update.Phone)) return InvalidPhoneMessage;
            if (string.IsNullOrWhiteSpace(update.Gender)) return GenderMessage;
            if (!update.Birthday.HasValue) return BirthdayMessage;
            if (update.Birthday.Value.Date > today.Date) return FutureBirthdayMessage;
            return null;
        }

        /// <summary>9 to 12 digits, spaces allowed, optionally starting with '+' (0912 345 678, +84912345678).</summary>
        public static bool IsPhone(string phone)
        {
            string compact = phone.Replace(" ", string.Empty);
            if (compact.StartsWith("+", StringComparison.Ordinal))
            {
                compact = compact.Substring(1);
            }

            if (compact.Length < 9 || compact.Length > 12)
            {
                return false;
            }

            foreach (char c in compact)
            {
                if (c < '0' || c > '9')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The cached backend date ("2004-05-27T00:00:00.000Z") as a calendar day, or null.</summary>
        public static DateTime? ParseBirthday(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime date)
                ? date.Date
                : (DateTime?)null;
        }
    }
}
