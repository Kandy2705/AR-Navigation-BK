#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Features.Auth;
using Game.Features.Chat;
using Game.Features.Settings;
using Game.Foundation.UI;
using Game.Foundation.UI.EditorTools;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.TestTools;

namespace TestAR.Tests.Editor.EditMode
{
    /// <summary>
    /// Phase 7 of the UI Toolkit → Canvas migration: settings, profile, change email, change password, support center
    /// and contact. A fake account backend answers at once, and the profile cache and tokens are restored after every test.
    /// When an asset is missing run Tools ▸ UI Canvas ▸ Run Phase 4-7 Setup.
    /// </summary>
    [Category("TestAR")]
    public sealed class UiCanvasSettingsEditModeTests
    {
        private const string KeyPrefix = "UiCanvasSettingsTest_";
        private const string ProfileJson = "{\"email\":\"kandy@example.com\",\"name\":\"Kandy\",\"phone\":\"04384983483\",\"gender\":\"Nữ\",\"birthday\":\"2004-05-27T00:00:00.000Z\"}";
        private static readonly string[] SavedKeys = { AppConst.KEY_CACHE, "ACCESS_TOKEN", "REFRESH_TOKEN", "PASSWORD" };

        private readonly Dictionary<string, string> savedPrefs = new Dictionary<string, string>();
        private IAccountApi originalApi;
        private Action<string> originalOpenUrl;
        private FakeAccountApi api;
        private IPhotoPicker originalPicker;

        [SetUp]
        public void SetUp()
        {
            foreach (string key in SavedKeys)
            {
                savedPrefs[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
                PlayerPrefs.DeleteKey(key);
            }

            originalApi = AccountServices.Api;
            originalOpenUrl = ContactInfo.OpenUrl;
            api = new FakeAccountApi();
            AccountServices.Api = api;
            originalPicker = PhotoPickers.Current;
            AuthFlow.Clear();
            ChatState.Clear();
            NavigationManager.pageHistory.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (string key in SavedKeys)
            {
                if (savedPrefs[key] == null)
                {
                    PlayerPrefs.DeleteKey(key);
                }
                else
                {
                    PlayerPrefs.SetString(key, savedPrefs[key]);
                }
            }

            PlayerPrefs.Save();
            AccountServices.Api = originalApi;
            ContactInfo.OpenUrl = originalOpenUrl;
            PhotoPickers.Current = originalPicker;
            AuthFlow.Clear();
            ChatState.Clear();
            NavigationManager.pageHistory.Clear();
        }

        // ------------------------------------------------------------------ models and content

        [Test]
        public void UserProfile_WhenTheCacheIsComplete_ReadsEveryField()
        {
            UserProfile profile = UserProfile.FromJson(ProfileJson);

            Assert.AreEqual("Kandy", profile.Name);
            Assert.AreEqual("04384983483", profile.Phone);
            Assert.AreEqual("kandy@example.com", profile.Email);
            Assert.AreEqual("Nữ", profile.Gender);
            Assert.AreEqual("27/05/2004", profile.Birthday);
        }

        [Test]
        public void UserProfile_WhenTheCacheIsMissingOrBroken_IsEmpty()
        {
            Assert.AreEqual(string.Empty, UserProfile.FromJson(string.Empty).Name);
            Assert.AreEqual(string.Empty, UserProfile.Load().Email, "nothing is cached");

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"^\[UserProfile\] The cached profile is unreadable"));
            Assert.AreEqual(string.Empty, UserProfile.FromJson("{broken").Email);
        }

        [Test]
        public void UserProfile_WhenTheBirthdayIsNotADate_KeepsTheRawText()
        {
            Assert.AreEqual("27/05/2004", UserProfile.DisplayBirthday("2004-05-27T00:00:00.000Z"));
            Assert.AreEqual("sometime", UserProfile.DisplayBirthday("sometime"));
            Assert.AreEqual(string.Empty, UserProfile.DisplayBirthday(null));
        }

        [Test]
        public void SupportContent_WhenFilteringByCategory_ReturnsThatCategoryOnly()
        {
            Assert.AreEqual(10, SupportContent.For(0).Count, "Tất cả");
            Assert.AreEqual(4, SupportContent.For(1).Count, "Tài khoản");
            Assert.AreEqual(4, SupportContent.For(2).Count, "Dẫn đường AR");
            Assert.AreEqual(2, SupportContent.For(3).Count, "Trợ lý AI");
            Assert.AreEqual(SupportContent.Entries.Length, SupportContent.For(-1).Count);
            Assert.AreEqual(4, SupportContent.Categories.Length, "one chip per category plus Tất cả");
        }

        // ------------------------------------------------------------------ session restore (refresh token)

        [Test]
        public void SessionRestorer_ShouldRestore_OnlyWhenRememberMeWasTicked()
        {
            var saved = new SavedCredentials(KeyPrefix);
            saved.Forget();
            PlayerPrefs.SetString("REFRESH_TOKEN", "old-refresh");
            try
            {
                Assert.IsFalse(SessionRestorer.ShouldRestore(saved), "\"Ghi nhớ tôi\" unticked: log in again");
                saved.Remember("a@b.com");
                Assert.IsTrue(SessionRestorer.ShouldRestore(saved));

                SessionRestorer.Forget();
                Assert.IsFalse(SessionRestorer.HasSavedSession);
                Assert.IsFalse(SessionRestorer.ShouldRestore(saved), "no token, nothing to restore");
            }
            finally
            {
                saved.Forget();
            }
        }

        // ------------------------------------------------------------------ register picture (uploaded after login)

        [Test]
        public void PendingAvatar_UploadsAfterTheFirstLoginAndThenForgetsIt()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pending_avatar_test_" + Guid.NewGuid().ToString("N"));
            var pending = new PendingAvatar(folder, () => api);
            try
            {
                pending.Save("New@B.com", null);
                Assert.IsFalse(pending.Has("new@b.com"), "no picture picked: the account keeps the default one");

                pending.Save("New@B.com", new byte[] { 1, 2, 3 });
                Assert.IsTrue(pending.Has(" new@b.com "), "email case and spaces do not matter");

                api.AvatarError = "offline";
                pending.UploadAfterLogin("new@b.com");
                Assert.IsTrue(pending.Has("new@b.com"), "a failed upload is tried again at the next login");

                api.AvatarError = null;
                api.AvatarUrl = "https://example.test/a.jpg";
                string uploaded = null;
                pending.UploadAfterLogin("new@b.com", url => uploaded = url);
                Assert.AreEqual(1, api.AvatarUploads.Count);
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, api.AvatarUploads[0]);
                Assert.AreEqual("https://example.test/a.jpg", uploaded);
                Assert.IsFalse(pending.Has("new@b.com"));

                pending.UploadAfterLogin("other@b.com");
                Assert.AreEqual(1, api.AvatarUploads.Count, "nothing kept for another account");
            }
            finally
            {
                if (System.IO.Directory.Exists(folder))
                {
                    System.IO.Directory.Delete(folder, true);
                }
            }
        }

        [Test]
        public void SessionRestorer_WithoutASavedToken_DoesNotCallTheBackend()
        {
            var refresh = new FakeRefreshApi();
            using (new RestorerScope(refresh, (_, __) => Assert.Fail("no session")))
            {
                bool? result = null;
                SessionRestorer.TryRestore(value => result = value);

                Assert.AreEqual(false, result);
                Assert.AreEqual(0, refresh.Calls);
            }
        }

        [Test]
        public void SessionRestorer_WhenTheTokenIsAccepted_StartsTheNewSession()
        {
            PlayerPrefs.SetString("REFRESH_TOKEN", "old-refresh");
            var refresh = new FakeRefreshApi { Result = new LoginRes { accessToken = "new-access", refreshToken = "new-refresh" } };
            LoginRes started = null;
            using (new RestorerScope(refresh, (session, _) => started = session))
            {
                bool? result = null;
                SessionRestorer.TryRestore(value => result = value);

                Assert.AreEqual(true, result);
                Assert.AreEqual("old-refresh", refresh.LastToken);
                Assert.AreEqual("new-access", started.accessToken);
            }
        }

        [Test]
        public void SessionRestorer_WhenTheTokenIsRejected_ForgetsIt()
        {
            PlayerPrefs.SetString("REFRESH_TOKEN", "revoked");
            PlayerPrefs.SetString("ACCESS_TOKEN", "expired");
            using (new RestorerScope(new FakeRefreshApi { Rejected = true }, (_, __) => Assert.Fail("no session")))
            {
                bool? result = null;
                SessionRestorer.TryRestore(value => result = value);

                Assert.AreEqual(false, result);
                Assert.IsFalse(PlayerPrefs.HasKey("REFRESH_TOKEN"));
                Assert.IsFalse(PlayerPrefs.HasKey("ACCESS_TOKEN"));
            }
        }

        [Test]
        public void SessionRestorer_WhenTheServerIsUnreachable_KeepsTheTokenForNextTime()
        {
            PlayerPrefs.SetString("REFRESH_TOKEN", "still-valid");
            using (new RestorerScope(new FakeRefreshApi(), (_, __) => Assert.Fail("no session")))
            {
                bool? result = null;
                SessionRestorer.TryRestore(value => result = value);

                Assert.AreEqual(false, result);
                Assert.AreEqual("still-valid", PlayerPrefs.GetString("REFRESH_TOKEN"));
            }
        }

        // ------------------------------------------------------------------ prefabs

        [TestCase(UiCanvasSettingsBuilder.SettingsName, PageID.MainSettings)]
        [TestCase(UiCanvasSettingsBuilder.ProfileName, PageID.Profile)]
        [TestCase(UiCanvasSettingsBuilder.ChangeEmailName, PageID.EmailChange)]
        [TestCase(UiCanvasSettingsBuilder.ChangePasswordName, PageID.PasswordChange)]
        [TestCase(UiCanvasSettingsBuilder.SupportCenterName, PageID.SupportCenter)]
        [TestCase(UiCanvasSettingsBuilder.ContactName, PageID.Contact)]
        public void SettingsPrefabs_WhenBuilt_HaveTheirPageIdAndEveryReferenceWired(string screen, PageID expected)
        {
            UiPage page = PrefabAsserts.LoadPage(screen);

            Assert.AreEqual(expected, page.Id);
            PrefabAsserts.AssertAllReferencesWired(page.gameObject, screen);
        }

        [Test]
        public void Shell_WhenBuilt_RoutesEveryScreenOnce()
        {
            var seen = new HashSet<PageID>();
            foreach (UiCanvasShellRoutes.Route route in UiCanvasShellRoutes.All)
            {
                Assert.IsTrue(seen.Add(route.Id), "duplicate route for " + route.Id);
                Assert.AreEqual(route.Id, PrefabAsserts.LoadPage(route.Screen).Id, route.Screen + " answers to its route's PageID");
            }

            foreach (PageID required in new[] { PageID.ARPage, PageID.HistoryPage, PageID.Chatbox, PageID.SearchPage, PageID.MainSettings, PageID.Profile, PageID.EmailChange, PageID.PasswordChange, PageID.SupportCenter, PageID.Contact })
            {
                Assert.Contains(required, new List<PageID>(seen));
            }
        }

        // ------------------------------------------------------------------ settings

        [Test]
        public void Settings_WhenShown_HighlightsTheSettingsTab()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.SettingsName, KeyPrefix))
            {
                harness.Open<SettingsUI>();

                Assert.AreEqual(UiBottomNav.SettingsTab, harness.Find<UiBottomNav>("Content/BottomNav").Selected);
                Assert.AreEqual(UiTheme.NavActive, harness.Find<TMP_Text>("Content/BottomNav/Tab3/Label").color);
                Assert.IsFalse(harness.Find<UiModal>("ConfirmSheet").IsVisible);
            }
        }

        [Test]
        public void Settings_WhenLogoutIsTapped_AsksFirstAndKeepsTheSessionOnCancel()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.SettingsName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                harness.Open<SettingsUI>();

                harness.Click("Content/LogoutButton");
                var modal = harness.Find<UiModal>("ConfirmSheet");
                Assert.IsTrue(modal.IsVisible);
                Assert.AreEqual(SettingsUI.LogoutTitle, harness.Find<TMP_Text>("ConfirmSheet/Panel/Title").text);
                Assert.AreEqual(UiTheme.DangerText, harness.Find<TMP_Text>("ConfirmSheet/Panel/Title").color, "the title is red");
                Assert.AreEqual(SettingsUI.LogoutMessage, harness.Find<TMP_Text>("ConfirmSheet/Panel/Message").text);

                harness.Click("ConfirmSheet/Panel/CancelButton");

                Assert.IsFalse(modal.IsVisible);
                Assert.IsTrue(PlayerPrefs.HasKey(AppConst.KEY_CACHE), "still signed in");
            }
        }

        [Test]
        public void Settings_WhenLogoutIsConfirmed_ForgetsTheUser()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.SettingsName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                PlayerPrefs.SetString("ACCESS_TOKEN", "token");
                PlayerPrefs.SetString("REFRESH_TOKEN", "refresh");
                PlayerPrefs.SetString("PASSWORD", "secret123");
                ChatState.Current = new ChatHistoryItem { id = "c1" };
                AuthFlow.BeginOtp("kandy@example.com", _ => { });
                harness.Open<SettingsUI>();

                harness.Click("Content/LogoutButton");
                harness.Click("ConfirmSheet/Panel/ConfirmButton");

                foreach (string key in SavedKeys)
                {
                    Assert.IsFalse(PlayerPrefs.HasKey(key), key + " was removed");
                }

                Assert.IsNull(ChatState.Current);
                Assert.AreEqual(string.Empty, AuthFlow.Email);
                Assert.AreEqual(PageID.WelcomePage, SettingsUI.AfterLogoutPage, "logging out offers both sign-in and sign-up");
            }
        }

        [Test]
        public void Settings_WhenAnEntryIsTapped_OpensItsScreen()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.SettingsName, KeyPrefix))
            {
                harness.Open<SettingsUI>();

                // No router here: each tap only logs that the screen is not available, and must not throw.
                LogAssert.Expect(LogType.Log, "[SettingsUI] Profile screen is not available.");
                harness.Click("Content/ProfileButton");
                LogAssert.Expect(LogType.Log, "[SettingsUI] SupportCenter screen is not available.");
                harness.Click("Content/SupportButton");
                LogAssert.Expect(LogType.Log, "[SettingsUI] Contact screen is not available.");
                harness.Click("Content/ContactButton");
            }
        }

        // ------------------------------------------------------------------ profile

        private const string ProfileForm = "Content/Form/Viewport/Content/";
        private const string ProfileCard = ProfileForm + "Card/";

        [Test]
        public void Profile_WhenShown_FillsEditableFieldsFromTheCacheWithNothingToSave()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);

                ProfileUI page = harness.Open<ProfileUI>();

                Assert.AreEqual("Kandy", harness.Find<UiTextField>(ProfileCard + "NameField").Text);
                Assert.AreEqual("04384983483", harness.Find<UiTextField>(ProfileCard + "PhoneField").Text);
                Assert.AreEqual("Nữ", harness.Find<UiSelectField>(ProfileCard + "GenderField").Value);
                Assert.AreEqual("27/05/2004", harness.Find<UiSelectField>(ProfileCard + "BirthdayField").Value);
                Assert.IsFalse(harness.Find<TMP_InputField>(ProfileCard + "NameField/Input").readOnly);
                Assert.IsFalse(harness.Find<TMP_InputField>(ProfileCard + "PhoneField/Input").readOnly);
                Assert.IsFalse(page.HasChanges);
                Assert.IsFalse(harness.Find<Button>(ProfileForm + "SaveButton").interactable, "nothing changed yet");
            }
        }

        [Test]
        public void Profile_WhenAFieldChanges_LetsTheUserSave()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                ProfileUI page = harness.Open<ProfileUI>();

                harness.Type(ProfileCard + "NameField", "Kandy Ngô");

                Assert.IsTrue(page.HasChanges);
                Assert.IsTrue(harness.Find<Button>(ProfileForm + "SaveButton").interactable);
            }
        }

        [Test]
        public void Profile_WhenSaved_SendsTheFourFieldsAndCachesTheBackendCopy()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                api.ServerName = "Kandy Ngô";
                ProfileUI page = harness.Open<ProfileUI>();

                harness.Type(ProfileCard + "NameField", "  Kandy Ngô ");
                harness.Type(ProfileCard + "PhoneField", "0912 345 678");
                harness.Click(ProfileForm + "SaveButton");

                Assert.AreEqual(1, api.ProfileUpdates.Count);
                ProfileUpdate sent = api.ProfileUpdates[0];
                Assert.AreEqual("Kandy Ngô", sent.Name, "trimmed");
                Assert.AreEqual("0912 345 678", sent.Phone);
                Assert.AreEqual("Nữ", sent.Gender);
                Assert.AreEqual(new DateTime(2004, 5, 27), sent.Birthday);

                UserProfile cached = UserProfile.Load();
                Assert.AreEqual("Kandy Ngô", cached.Name);
                Assert.AreEqual("0912 345 678", cached.Phone);
                Assert.AreEqual("kandy@example.com", cached.Email, "the email is not part of the update");
                Assert.IsFalse(page.HasChanges, "the saved values are the new baseline");
                Assert.IsTrue(harness.Overlay.gameObject.activeSelf, "the saved message shows");
            }
        }

        [Test]
        public void Profile_WhenAFieldIsInvalid_ShowsWhyAndSendsNothing()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                harness.Open<ProfileUI>();

                harness.Type(ProfileCard + "PhoneField", "abc");
                harness.Click(ProfileForm + "SaveButton");

                Assert.AreEqual(ProfileEdit.InvalidPhoneMessage, ProfileError(harness));
                Assert.AreEqual(0, api.ProfileUpdates.Count);

                harness.Type(ProfileCard + "PhoneField", "0912345678");
                harness.Type(ProfileCard + "NameField", "   ");
                harness.Click(ProfileForm + "SaveButton");

                Assert.AreEqual(ProfileEdit.NameMessage, ProfileError(harness));
                Assert.AreEqual(0, api.ProfileUpdates.Count);
            }
        }

        [Test]
        public void Profile_WhenTheBackendRefuses_ShowsItsMessageAndKeepsTheEdit()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                api.ProfileError = "Token Supabase không hợp lệ hoặc đã hết hạn.";
                ProfileUI page = harness.Open<ProfileUI>();

                harness.Type(ProfileCard + "NameField", "Kandy Ngô");
                harness.Click(ProfileForm + "SaveButton");

                Assert.AreEqual(api.ProfileError, ProfileError(harness));
                Assert.AreEqual("Kandy", UserProfile.Load().Name, "nothing cached");
                Assert.IsTrue(page.HasChanges, "the edit is still there to retry");
            }
        }

        [Test]
        public void Profile_WhenAGenderIsPicked_ShowsItAndCountsAsAChange()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                ProfileUI page = harness.Open<ProfileUI>();

                harness.Click(ProfileCard + "GenderField");
                Assert.IsTrue(harness.Sheet.IsVisible);
                harness.Find<UiOptionColumn>("PickerSheet/Panel/Columns/Column1").Select(0, false); // Nam
                harness.Click("PickerSheet/Panel/DoneButton");

                Assert.AreEqual("Nam", harness.Find<UiSelectField>(ProfileCard + "GenderField").Value);
                Assert.IsTrue(page.HasChanges);
            }
        }

        [Test]
        public void ProfileEdit_WhenCheckingPhones_AcceptsVietnameseShapes()
        {
            Assert.IsTrue(ProfileEdit.IsPhone("0912345678"));
            Assert.IsTrue(ProfileEdit.IsPhone("0912 345 678"));
            Assert.IsTrue(ProfileEdit.IsPhone("+84912345678"));
            Assert.IsTrue(ProfileEdit.IsPhone("04384983483"));
            Assert.IsFalse(ProfileEdit.IsPhone("12345"));
            Assert.IsFalse(ProfileEdit.IsPhone("09x2345678"));
        }

        [Test]
        public void ProfileEdit_WhenTheBirthdayIsInTheFuture_RefusesIt()
        {
            var today = new DateTime(2026, 12, 10);
            var update = new ProfileUpdate { Name = "A", Phone = "0912345678", Gender = "Nam", Birthday = today.AddDays(1) };

            Assert.AreEqual(ProfileEdit.FutureBirthdayMessage, ProfileEdit.Validate(update, today));
            update.Birthday = new DateTime(2004, 5, 27);
            Assert.IsNull(ProfileEdit.Validate(update, today));
        }

        [Test]
        public void RestAccountApi_WhenTheBackendWrapsTheUser_ReadsIt()
        {
            RegisterRes user = RestAccountApi.ParseProfile(
                "{\"success\":true,\"data\":{\"name\":\"Kandy\",\"phone\":\"0912345678\",\"gender\":\"Nữ\",\"birthday\":\"2004-05-27T00:00:00Z\"},\"message\":\"ok\"}");

            Assert.NotNull(user);
            Assert.AreEqual("Kandy", user.name);
            Assert.IsNull(RestAccountApi.ParseProfile("{\"success\":true}"));
            Assert.IsNull(RestAccountApi.ParseProfile(string.Empty));
        }

        [Test]
        public void Profile_WhenAPhotoIsPicked_UploadsAShrunkJpegAndShowsIt()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                var picker = new FakePhotoPicker { Photo = Solid(1200, 800) };
                PhotoPickers.Current = picker;
                api.AvatarUrl = "https://example.com/signed/avatar.jpg";
                ProfileUI page = harness.Open<ProfileUI>();
                Assert.IsNull(page.ShownPhoto, "the placeholder shows before a picture exists");

                harness.Click(ProfileForm + "Avatar");

                byte[] sent = api.AvatarUploads.Single();
                Assert.AreEqual(0xFF, sent[0], "JPEG");
                Assert.AreEqual(0xD8, sent[1]);
                var decoded = new Texture2D(2, 2);
                decoded.LoadImage(sent);
                Assert.AreEqual(ProfilePhoto.UploadSize, Mathf.Max(decoded.width, decoded.height), "shrunk to the upload size");
                UnityEngine.Object.DestroyImmediate(decoded);

                Assert.AreSame(picker.Photo, page.ShownPhoto);
                Assert.IsFalse(harness.Root.transform.Find(ProfileForm + "Avatar/Icon").gameObject.activeSelf);
                Assert.AreEqual(api.AvatarUrl, UserProfile.Load().AvatarUrl, "the link is kept for next time");
            }
        }

        [Test]
        public void Profile_WhenTheUploadFails_KeepsThePlaceholderAndSaysWhy()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                PhotoPickers.Current = new FakePhotoPicker { Photo = Solid(64, 64) };
                api.AvatarError = "Ảnh đại diện tối đa 2 MB.";
                ProfileUI page = harness.Open<ProfileUI>();

                harness.Click(ProfileForm + "Avatar");

                Assert.IsNull(page.ShownPhoto);
                Assert.AreEqual(api.AvatarError, ProfileError(harness));
            }
        }

        [Test]
        public void Profile_WhenNoPickerExists_SaysSoAndUploadsNothing()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                PhotoPickers.Current = new FakePhotoPicker { Error = PhotoPickers.UnavailableMessage };
                harness.Open<ProfileUI>();

                harness.Click(ProfileForm + "Avatar");

                Assert.AreEqual(PhotoPickers.UnavailableMessage, ProfileError(harness));
                Assert.AreEqual(0, api.AvatarUploads.Count);
            }
        }

        [Test]
        public void ProfilePhoto_WhenFitting_KeepsTheAspectAndNeverUpscales()
        {
            Assert.AreEqual(new Vector2Int(512, 341), ProfilePhoto.FitWithin(1200, 800, 512));
            Assert.AreEqual(new Vector2Int(341, 512), ProfilePhoto.FitWithin(800, 1200, 512));
            Assert.AreEqual(new Vector2Int(300, 200), ProfilePhoto.FitWithin(300, 200, 512));
        }

        private static Texture2D Solid(int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(200, 80, 40, 255);
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private sealed class FakePhotoPicker : IPhotoPicker
        {
            public Texture2D Photo;
            public string Error;

            public bool Available => Error == null;

            public void Pick(Action<Texture2D> picked, Action<string> failed)
            {
                if (Error != null)
                {
                    failed(Error);
                    return;
                }

                picked(Photo);
            }
        }

        private static string ProfileError(PageHarness harness)
        {
            Transform label = harness.Root.transform.Find(ProfileForm + "ErrorLabel");
            return label != null && label.gameObject.activeSelf ? label.GetComponent<TMP_Text>().text : string.Empty;
        }

        [Test]
        public void Profile_WhenNothingIsCached_ShowsEmptyFields()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ProfileName, KeyPrefix))
            {
                harness.Open<ProfileUI>();

                Assert.AreEqual(string.Empty, harness.Find<UiTextField>("Content/Form/Viewport/Content/Card/NameField").Text);
                Assert.IsFalse(harness.Find<UiSelectField>("Content/Form/Viewport/Content/Card/GenderField").HasValue);
            }
        }

        // ------------------------------------------------------------------ change password

        [Test]
        public void ChangePassword_WhenTheInputIsNotAcceptable_ShowsTheFirstProblem()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangePasswordName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                harness.Open<ChangePasswordUI>();

                harness.Click("Content/ChangeButton");
                Assert.AreEqual(ChangePasswordUI.EmptyMessage, harness.ErrorText);

                harness.Type("Content/Card/OldField", "oldpass1");
                harness.Type("Content/Card/NewField", "newpass12");
                harness.Type("Content/Card/ConfirmField", "different1");
                harness.Click("Content/ChangeButton");
                Assert.AreEqual(ChangePasswordUI.MismatchMessage, harness.ErrorText);

                harness.Type("Content/Card/NewField", "oldpass1");
                harness.Type("Content/Card/ConfirmField", "oldpass1");
                harness.Click("Content/ChangeButton");
                Assert.AreEqual(ChangePasswordUI.SameMessage, harness.ErrorText);

                harness.Type("Content/Card/NewField", "short");
                harness.Type("Content/Card/ConfirmField", "short");
                harness.Click("Content/ChangeButton");
                Assert.AreEqual(ChangePasswordUI.WeakMessage, harness.ErrorText);

                Assert.IsEmpty(api.PasswordOtpRequests, "no code is requested for a bad form");
            }
        }

        [Test]
        public void ChangePassword_WhenNoAccountIsCached_AsksToSignInAgain()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangePasswordName, KeyPrefix))
            {
                harness.Open<ChangePasswordUI>();
                FillPasswordForm(harness, "oldpass1", "newpass12");

                harness.Click("Content/ChangeButton");

                Assert.AreEqual(ChangePasswordUI.NoAccountMessage, harness.ErrorText);
            }
        }

        [Test]
        public void ChangePassword_WhenACodeWasSentRecently_ShowsHowLongToWait()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangePasswordName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                api.Cooldown = 42;
                harness.Open<ChangePasswordUI>();
                FillPasswordForm(harness, "oldpass1", "newpass12");

                harness.Click("Content/ChangeButton");

                Assert.AreEqual(ChangePasswordUI.WaitMessage(42), harness.ErrorText);
                Assert.IsEmpty(api.PasswordOtpRequests);
            }
        }

        [Test]
        public void ChangePassword_WhenTheFormIsValid_SendsACodeAndHandsOverToTheOtpScreen()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangePasswordName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                harness.Open<ChangePasswordUI>();
                FillPasswordForm(harness, "oldpass1", "newpass12");

                harness.Click("Content/ChangeButton");

                CollectionAssert.AreEqual(new[] { "kandy@example.com" }, api.PasswordOtpRequests);
                Assert.AreEqual("kandy@example.com", AuthFlow.Email);
                Assert.IsNotNull(AuthFlow.OnOtpConfirmed, "the OTP screen knows what to do with the code");
                Assert.IsEmpty(api.PasswordChanges, "nothing changes before the code is entered");
            }
        }

        [Test]
        public void ChangePassword_WhenTheCodeComesBack_ChangesThePasswordAndShowsTheSuccessCard()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangePasswordName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                var page = harness.Open<ChangePasswordUI>();
                FillPasswordForm(harness, "oldpass1", "newpass12");
                harness.Click("Content/ChangeButton");

                AuthFlow.ConfirmOtp("1234");
                page.Show(); // the router shows the page again when the OTP screen goes back

                CollectionAssert.AreEqual(new[] { "kandy@example.com|oldpass1|newpass12|1234" }, api.PasswordChanges);
                Assert.IsTrue(harness.Overlay.IsVisible);
                Assert.AreEqual(ChangePasswordUI.SuccessTitle, harness.Find<TMP_Text>("StatusOverlay/Card/Title").text);
                Assert.IsFalse(PlayerPrefs.HasKey("PASSWORD"), "the app never stores the password");
                Assert.AreEqual(string.Empty, AuthFlow.Email, "the flow is finished");
            }
        }

        [Test]
        public void ChangePassword_WhenTheBackendRejects_ShowsTheErrorAndAllowsRetrying()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangePasswordName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                api.ChangeError = "boom";
                var page = harness.Open<ChangePasswordUI>();
                FillPasswordForm(harness, "oldpass1", "newpass12");
                harness.Click("Content/ChangeButton");
                AuthFlow.ConfirmOtp("1234");
                LogAssert.Expect(LogType.Warning, "[ChangePasswordUI] Could not change the password: boom");

                page.Show();

                Assert.AreEqual(ChangePasswordUI.FailedMessage, harness.ErrorText);
                Assert.IsTrue(harness.Find<Button>("Content/ChangeButton").interactable);
                Assert.IsFalse(harness.Overlay.IsVisible);
            }
        }

        [Test]
        public void ChangePassword_WhenShownAgainFromScratch_ClearsTheFields()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangePasswordName, KeyPrefix))
            {
                var page = harness.Open<ChangePasswordUI>();
                FillPasswordForm(harness, "oldpass1", "newpass12");

                page.Show();

                Assert.IsTrue(harness.Find<UiTextField>("Content/Card/OldField").IsEmpty);
                Assert.IsTrue(harness.Find<UiTextField>("Content/Card/NewField").IsEmpty);
            }
        }

        // ------------------------------------------------------------------ change email

        [Test]
        public void ChangeEmail_WhenTheAddressIsNotAcceptable_ShowsTheMatchingMessage()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangeEmailName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                harness.Open<ChangeEmailUI>();

                harness.Type("Content/Card/EmailField", "not-an-email");
                harness.Click("Content/ContinueButton");
                Assert.AreEqual(ChangeEmailUI.InvalidEmailMessage, harness.ErrorText);

                harness.Type("Content/Card/EmailField", "KANDY@example.com");
                harness.Click("Content/ContinueButton");
                Assert.AreEqual(ChangeEmailUI.SameEmailMessage, harness.ErrorText);

                Assert.IsEmpty(api.EmailOtpRequests);
            }
        }

        [Test]
        public void ChangeEmail_WhenTheCodeComesBack_UpdatesTheCachedEmailAndShowsTheSuccessCard()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangeEmailName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                var page = harness.Open<ChangeEmailUI>();
                harness.Type("Content/Card/EmailField", " new@example.com ");

                harness.Click("Content/ContinueButton");

                CollectionAssert.AreEqual(new[] { "new@example.com" }, api.EmailOtpRequests);
                Assert.AreEqual("new@example.com", AuthFlow.Email);

                AuthFlow.ConfirmOtp("4321");
                page.Show();

                CollectionAssert.AreEqual(new[] { "new@example.com|4321" }, api.EmailChanges);
                Assert.IsTrue(harness.Overlay.IsVisible);
                Assert.AreEqual(ChangeEmailUI.SuccessTitle, harness.Find<TMP_Text>("StatusOverlay/Card/Title").text);
                Assert.AreEqual("new@example.com", UserProfile.Load().Email);
                Assert.AreEqual("Kandy", UserProfile.Load().Name, "the rest of the profile is untouched");
            }
        }

        // ------------------------------------------------------------------ support center

        [Test]
        public void SupportCenter_WhenShown_ListsEveryQuestionFolded()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.SupportCenterName, KeyPrefix))
            {
                var page = harness.Open<SupportCenterUI>();

                Assert.AreEqual(SupportContent.Entries.Length, page.Items.Count);
                Assert.AreEqual(0, harness.Find<UiChipRow>("Content/CategoryChips").Selected, "All is chosen");
                Assert.AreEqual(SupportContent.Entries[0].Question, page.Items[0].Question);
                foreach (UiAccordionItem item in page.Items)
                {
                    Assert.IsFalse(item.IsOpen);
                }
            }
        }

        [Test]
        public void SupportCenter_WhenACategoryIsChosen_ShowsOnlyItsQuestions()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.SupportCenterName, KeyPrefix))
            {
                var page = harness.Open<SupportCenterUI>();
                var chips = harness.Find<UiChipRow>("Content/CategoryChips");

                chips.Select(1, true);
                Assert.AreEqual(4, page.Items.Count, "Tài khoản");

                chips.Select(3, true);
                Assert.AreEqual(2, page.Items.Count, "Trợ lý AI");

                chips.Select(3, true);
                Assert.AreEqual(0, chips.Selected - 3, "the chosen chip stays chosen: one category is always active");
                Assert.AreEqual(2, page.Items.Count);

                chips.Select(0, true);
                Assert.AreEqual(SupportContent.Entries.Length, page.Items.Count, "back to All");
            }
        }

        [Test]
        public void SupportCenter_WhenAQuestionIsTapped_UnfoldsItsAnswer()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.SupportCenterName, KeyPrefix))
            {
                var page = harness.Open<SupportCenterUI>();
                UiAccordionItem second = page.Items[1];
                PageHarness.Wake(second.gameObject);
                Transform answer = second.transform.Find("Answer");
                Assert.IsFalse(answer.gameObject.activeSelf);

                second.transform.Find("Header").GetComponent<Button>().onClick.Invoke();

                Assert.IsTrue(second.IsOpen);
                Assert.IsTrue(answer.gameObject.activeSelf);
                Assert.AreEqual(SupportContent.Entries[1].Answer, answer.GetComponent<TMP_Text>().text);
                Assert.AreEqual(90f, second.transform.Find("Header/Chevron").localEulerAngles.z, 0.01f, "the chevron points up when open");

                second.transform.Find("Header").GetComponent<Button>().onClick.Invoke();
                Assert.IsFalse(second.IsOpen);
                Assert.IsFalse(answer.gameObject.activeSelf);
            }
        }

        // ------------------------------------------------------------------ contact

        [Test]
        public void Contact_WhenShown_ShowsTheContactDetails()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ContactName, KeyPrefix))
            {
                harness.Open<ContactUI>();

                Assert.AreEqual(ContactInfo.Address, harness.Find<TMP_Text>("Content/AddressValue").text);
                Assert.AreEqual(ContactInfo.Phone, harness.Find<TMP_Text>("Content/PhoneValue").text);
                Assert.AreEqual(ContactInfo.Email, harness.Find<TMP_Text>("Content/EmailValue").text);
            }
        }

        [Test]
        public void Contact_WhenSendEmailIsTapped_OpensTheMailApp()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ContactName, KeyPrefix))
            {
                var opened = new List<string>();
                ContactInfo.OpenUrl = opened.Add;
                harness.Open<ContactUI>();

                harness.Click("Content/SendEmailButton");

                CollectionAssert.AreEqual(new[] { "mailto:" + ContactInfo.Email }, opened);
            }
        }

        [Test]
        public void Contact_WhenARowIsTapped_OpensTheMapTheDialerOrTheMailApp()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ContactName, KeyPrefix))
            {
                var opened = new List<string>();
                ContactInfo.OpenUrl = opened.Add;
                harness.Open<ContactUI>();

                harness.Click("Content/AddressRow");
                harness.Click("Content/PhoneRow");
                harness.Click("Content/EmailRow");

                CollectionAssert.AreEqual(new[] { ContactInfo.MapsUrl, "tel:0865127514", "mailto:" + ContactInfo.Email }, opened);
            }
        }

        [Test]
        public void ContactInfo_Links_AreValidForTheirApps()
        {
            Assert.AreEqual("0865127514", ContactInfo.DialDigits("0865 127 514"));
            Assert.AreEqual("+84865127514", ContactInfo.DialDigits("+84 865-127-514"));
            StringAssert.StartsWith("geo:0,0?q=", ContactInfo.MapsUrlFor(true));
            StringAssert.StartsWith("https://www.google.com/maps/search/?api=1&query=", ContactInfo.MapsUrlFor(false));
            StringAssert.DoesNotContain(" ", ContactInfo.MapsUrlFor(false), "the address is URL-encoded");
            Assert.AreEqual(ContactInfo.Address, Uri.UnescapeDataString(ContactInfo.MapsUrlFor(true).Substring("geo:0,0?q=".Length)));
        }

        // ------------------------------------------------------------------ helpers

        private static void FillPasswordForm(PageHarness harness, string oldPassword, string newPassword)
        {
            harness.Type("Content/Card/OldField", oldPassword);
            harness.Type("Content/Card/NewField", newPassword);
            harness.Type("Content/Card/ConfirmField", newPassword);
        }

        [Test]
        public void ChangePassword_WhenTheBackendSaysTheOldPasswordIsWrong_ShowsThatMessage()
        {
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.ChangePasswordName, KeyPrefix))
            {
                PlayerPrefs.SetString(AppConst.KEY_CACHE, ProfileJson);
                api.ChangeError = "Mật khẩu cũ không chính xác. Vui lòng thử lại.";
                var page = harness.Open<ChangePasswordUI>();
                FillPasswordForm(harness, "typo-old1", "newpass12");
                harness.Click("Content/ChangeButton");
                AuthFlow.ConfirmOtp("1234");
                LogAssert.Expect(LogType.Warning, "[ChangePasswordUI] Could not change the password: " + api.ChangeError);

                page.Show();

                Assert.AreEqual(ChangePasswordUI.WrongOldMessage, harness.ErrorText);
            }
        }

        private sealed class RestorerScope : IDisposable
        {
            private readonly ISessionRefreshApi previousApi = SessionRestorer.Api;
            private readonly Action<LoginRes, string> previousStart = SessionRestorer.StartSession;

            public RestorerScope(ISessionRefreshApi api, Action<LoginRes, string> start)
            {
                SessionRestorer.Api = api;
                SessionRestorer.StartSession = start;
            }

            public void Dispose()
            {
                SessionRestorer.Api = previousApi;
                SessionRestorer.StartSession = previousStart;
            }
        }

        private sealed class FakeRefreshApi : ISessionRefreshApi
        {
            public int Calls;
            public string LastToken;
            public LoginRes Result;
            public bool Rejected;

            public void Refresh(string refreshToken, Action<LoginRes> onSuccess, Action<bool> onError)
            {
                Calls++;
                LastToken = refreshToken;
                if (Result != null)
                {
                    onSuccess(Result);
                }
                else
                {
                    onError(Rejected);
                }
            }
        }

        private sealed class FakeAccountApi : IAccountApi
        {
            public readonly List<ProfileUpdate> ProfileUpdates = new List<ProfileUpdate>();
            public readonly List<byte[]> AvatarUploads = new List<byte[]>();
            public string AvatarUrl;
            public string AvatarError;
            public string ProfileError;
            public string ServerName;
            public readonly List<string> PasswordOtpRequests = new List<string>();
            public readonly List<string> PasswordChanges = new List<string>();
            public readonly List<string> EmailOtpRequests = new List<string>();
            public readonly List<string> EmailChanges = new List<string>();
            public int Cooldown;
            public string ChangeError;

            public int OtpCooldownSeconds => Cooldown;

            public void RequestPasswordOtp(string email, Action onSuccess, Action<string> onError)
            {
                PasswordOtpRequests.Add(email);
                onSuccess();
            }

            public void ChangePassword(string email, string oldPassword, string newPassword, string otp, Action onSuccess, Action<string> onError)
            {
                if (ChangeError != null)
                {
                    onError(ChangeError);
                    return;
                }

                PasswordChanges.Add($"{email}|{oldPassword}|{newPassword}|{otp}");
                onSuccess();
            }

            public void RequestEmailOtp(string newEmail, Action onSuccess, Action<string> onError)
            {
                EmailOtpRequests.Add(newEmail);
                onSuccess();
            }

            public void ChangeEmail(string newEmail, string otp, Action onSuccess, Action<string> onError)
            {
                EmailChanges.Add(newEmail + "|" + otp);
                onSuccess();
            }

            public void UpdateProfile(ProfileUpdate update, Action<RegisterRes> onSuccess, Action<string> onError)
            {
                if (ProfileError != null)
                {
                    onError(ProfileError);
                    return;
                }

                ProfileUpdates.Add(update);
                // The backend answers with the stored user; ServerName stands in for a value it normalised.
                onSuccess(new RegisterRes { name = ServerName ?? update.Name, phone = update.Phone, gender = update.Gender });
            }

            public void UploadAvatar(byte[] jpeg, Action<RegisterRes> onSuccess, Action<string> onError)
            {
                if (AvatarError != null)
                {
                    onError(AvatarError);
                    return;
                }

                AvatarUploads.Add(jpeg);
                onSuccess(new RegisterRes { avatarUrl = AvatarUrl });
            }
        }
    }
}
#endif
