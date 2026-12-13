using System;
using System.Collections.Generic;
using Game.Features.Auth;
using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Settings
{
    /// <summary>
    /// "Thông tin cá nhân": the signed-in user's name, phone, gender and birthday, editable in place (gender and
    /// birthday in the picker sheet), saved with "Lưu" through users/update-customer. "Lưu" only works once something
    /// changed. Tapping the picture picks a photo, which is shrunk and uploaded at once through users/avatar.
    /// Email and password have their own screens because both need a one-time code.
    /// </summary>
    public class ProfileUI : UiPage
    {
        public const string SavedTitle = "Đã lưu";
        public const string SavedMessage = "Thông tin cá nhân của bạn đã được cập nhật.";
        public const string GenderPickerTitle = "Chọn giới tính";
        public const string BirthdayPickerTitle = "Chọn ngày sinh";
        public const string AvatarSavedTitle = "Đã cập nhật";
        public const string AvatarSavedMessage = "Ảnh đại diện mới đã được lưu.";

        [SerializeField] private Button backButton;
        [SerializeField] private Button avatarButton;
        [SerializeField] private RawImage avatarPhoto;
        [SerializeField] private GameObject avatarPlaceholder;
        [SerializeField] private Button saveButton;
        [SerializeField] private TMP_Text saveLabel;
        [SerializeField] private UiTextField nameField;
        [SerializeField] private UiTextField phoneField;
        [SerializeField] private UiSelectField genderField;
        [SerializeField] private UiSelectField birthdayField;
        [SerializeField] private TMP_Text errorLabel;
        [SerializeField] private Button changeEmailButton;
        [SerializeField] private Button changePasswordButton;
        [SerializeField] private UiPickerSheet pickerSheet;
        [SerializeField] private UiBusyOverlay busy;
        [SerializeField] private UiStatusOverlay savedOverlay;

        private ProfileUpdate saved = new ProfileUpdate();
        private DateTime? birthday;
        private bool saving;
        private Texture2D shownPhoto;
        private Coroutine photoDownload;

        /// <summary>True when a field differs from what is saved.</summary>
        public bool HasChanges => !Current().SameAs(saved);

        private void Awake()
        {
            backButton.onClick.AddListener(GoBack);
            avatarButton.onClick.AddListener(PickAvatar);
            saveButton.onClick.AddListener(Save);
            changeEmailButton.onClick.AddListener(() => OpenPage(PageID.EmailChange));
            changePasswordButton.onClick.AddListener(() => OpenPage(PageID.PasswordChange));
            nameField.ValueChanged += _ => FieldsChanged();
            phoneField.ValueChanged += _ => FieldsChanged();
            genderField.Clicked += OpenGenderPicker;
            birthdayField.Clicked += OpenBirthdayPicker;
            nameField.SetReadOnly(false);
            phoneField.SetReadOnly(false);
        }

        protected override void OnShow()
        {
            saving = false;
            busy.Hide();
            savedOverlay.Hide();
            pickerSheet.Hide();
            errorLabel.ShowMessage(null);
            UserProfile profile = UserProfile.Load();
            Fill(profile);
            LoadPhoto(profile.AvatarUrl);
            RefreshPhotoLink(profile.AvatarUrl);
        }

        /// <summary>
        /// The cached link is signed for one day only, and is still empty when this screen opens before the login's
        /// profile request returns; so the screen asks users/me again and shows the picture from the fresh link.
        /// </summary>
        private void RefreshPhotoLink(string cachedUrl)
        {
            string token = PlayerPrefs.GetString(LoginSession.AccessTokenKey, string.Empty);
            if (!Application.isPlaying || string.IsNullOrEmpty(token))
            {
                return;
            }

            new ProfileService().GetUserProfile(token)
                .Then(fromServer =>
                {
                    string url = fromServer?.avatarUrl ?? string.Empty;
                    AccountSession.UpdateCachedAvatar(url);
                    if (this == null || !isActiveAndEnabled || saving || (url == cachedUrl && shownPhoto != null))
                    {
                        return; // screen gone, an upload is setting its own picture, or the picture is already shown
                    }

                    LoadPhoto(url);
                })
                .Catch(error => Debug.LogWarning("[ProfileUI] Could not refresh the profile picture: " + error.Message));
        }

        private void OnDestroy()
        {
            ProfilePhoto.Discard(shownPhoto);
        }

        /// <summary>The picture on screen; null shows the placeholder figure.</summary>
        public Texture ShownPhoto => avatarPhoto.gameObject.activeSelf ? avatarPhoto.texture : null;

        private void LoadPhoto(string url)
        {
            if (photoDownload != null)
            {
                StopCoroutine(photoDownload);
                photoDownload = null;
            }

            if (shownPhoto == null)
            {
                ShowPhoto(null);
            }

            if (string.IsNullOrEmpty(url) || !Application.isPlaying)
            {
                return;
            }

            photoDownload = StartCoroutine(ProfilePhoto.Download(url, texture =>
            {
                photoDownload = null;
                if (texture != null)
                {
                    ShowPhoto(texture);
                }
            }));
        }

        private void ShowPhoto(Texture2D texture)
        {
            if (shownPhoto != null && shownPhoto != texture)
            {
                ProfilePhoto.Discard(shownPhoto);
            }

            shownPhoto = texture;
            avatarPhoto.texture = texture;
            avatarPhoto.gameObject.SetActive(texture != null);
            avatarPlaceholder.SetActive(texture == null);
            if (texture != null)
            {
                CropToSquare(texture);
            }
        }

        /// <summary>Fills the square tile without stretching: the middle square of the picture.</summary>
        private void CropToSquare(Texture texture)
        {
            float w = texture.width;
            float h = texture.height;
            avatarPhoto.uvRect = w >= h
                ? new Rect((1f - h / w) * 0.5f, 0f, h / w, 1f)
                : new Rect(0f, (1f - w / h) * 0.5f, 1f, w / h);
        }

        private void PickAvatar()
        {
            if (saving)
            {
                return;
            }

            errorLabel.ShowMessage(null);
            PhotoPickers.Current.Pick(UploadAvatar, message => errorLabel.ShowMessage(message));
        }

        private void UploadAvatar(Texture2D picked)
        {
            byte[] jpeg = ProfilePhoto.PrepareForUpload(picked);
            SetSaving(true);
            AccountServices.Api.UploadAvatar(
                jpeg,
                fromServer =>
                {
                    SetSaving(false);
                    AccountSession.UpdateCachedAvatar(fromServer?.avatarUrl);
                    ShowPhoto(picked);
                    savedOverlay.ShowThen(AvatarSavedTitle, AvatarSavedMessage, 1.4f, null);
                },
                reason =>
                {
                    ProfilePhoto.Discard(picked);
                    Failed(reason);
                });
        }

        private void Fill(UserProfile profile)
        {
            saved = profile.ToUpdate();
            nameField.Text = profile.Name;
            phoneField.Text = profile.Phone;
            genderField.SetValue(profile.Gender);
            birthday = profile.BirthdayDate;
            // A birthday that does not parse still shows as the backend sent it.
            birthdayField.SetValue(birthday.HasValue ? BirthdayFormat.Display(birthday.Value) : profile.Birthday);
            RefreshSaveButton();
        }

        /// <summary>The form as the user left it (trimmed).</summary>
        private ProfileUpdate Current()
        {
            return new ProfileUpdate
            {
                Name = nameField.Text.Trim(),
                Phone = phoneField.Text.Trim(),
                Gender = genderField.Value ?? string.Empty,
                Birthday = birthday,
            };
        }

        private void FieldsChanged()
        {
            errorLabel.ShowMessage(null);
            RefreshSaveButton();
        }

        private void RefreshSaveButton()
        {
            bool enabled = !saving && HasChanges;
            saveButton.interactable = enabled;
            saveLabel.color = enabled ? UiTheme.Accent : UiTheme.TextSecondary;
        }

        private void Save()
        {
            if (saving || !HasChanges)
            {
                return;
            }

            ProfileUpdate update = Current();
            string error = ProfileEdit.Validate(update, DateTime.Today);
            if (error != null)
            {
                errorLabel.ShowMessage(error);
                return;
            }

            errorLabel.ShowMessage(null);
            SetSaving(true);
            AccountServices.Api.UpdateProfile(update, fromServer => Saved(fromServer, update), Failed);
        }

        private void Saved(RegisterRes fromServer, ProfileUpdate sent)
        {
            AccountSession.UpdateCachedProfile(fromServer, sent);
            SetSaving(false);
            Fill(UserProfile.Load());
            savedOverlay.ShowThen(SavedTitle, SavedMessage, 1.4f, null);
        }

        private void Failed(string reason)
        {
            SetSaving(false);
            Debug.LogWarning("[ProfileUI] The profile was not saved: " + reason);
            errorLabel.ShowMessage(reason);
        }

        private void SetSaving(bool value)
        {
            saving = value;
            if (value)
            {
                busy.Show();
            }
            else
            {
                busy.Hide();
            }

            RefreshSaveButton();
        }

        private void OpenGenderPicker()
        {
            int selected = Array.IndexOf(RegisterUI.Genders, genderField.Value);
            var layout = new List<UiPickerSheet.Column>
            {
                new UiPickerSheet.Column { Options = RegisterUI.Genders, Selected = Math.Max(0, selected) },
            };

            pickerSheet.Show(GenderPickerTitle, layout, picked =>
            {
                genderField.SetValue(RegisterUI.Genders[picked[0]]);
                FieldsChanged();
            });
        }

        private void OpenBirthdayPicker()
        {
            DateTime current = birthday ?? new DateTime(2000, 1, 1);
            List<int> years = BirthdayFormat.Years(DateTime.Today);
            int yearIndex = years.IndexOf(current.Year);

            var layout = new List<UiPickerSheet.Column>
            {
                new UiPickerSheet.Column { Options = BirthdayFormat.Days(), Selected = current.Day - 1 },
                new UiPickerSheet.Column { Options = BirthdayFormat.Months(), Selected = current.Month - 1 },
                new UiPickerSheet.Column { Options = years.ConvertAll(year => year.ToString()), Selected = Math.Max(0, yearIndex) },
            };

            pickerSheet.Show(BirthdayPickerTitle, layout, picked =>
            {
                birthday = BirthdayFormat.Clamp(years[picked[2]], picked[1] + 1, picked[0] + 1);
                birthdayField.SetValue(BirthdayFormat.Display(birthday.Value));
                FieldsChanged();
            });
        }
    }
}
