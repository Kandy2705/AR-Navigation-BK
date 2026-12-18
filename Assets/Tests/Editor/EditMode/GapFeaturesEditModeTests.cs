#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ARNavB9V2.Data;
using Game.Features.Auth;
using Game.Features.Chat;
using Game.Features.Events;
using Game.Features.Feedback;
using Game.Features.Home;
using Game.Features.RouteHistory;
using Game.Features.Settings;
using Game.Features.Telemetry;
using Game.Foundation.Net;
using Game.Foundation.UI;
using Game.Foundation.UI.EditorTools;
using NUnit.Framework;
using Proyecto26;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace TestAR.Tests.Editor.EditMode
{
    /// <summary>
    /// The thesis gap features on the app side: guest mode, navigation logs, error reports, feedback, route history and
    /// events. Pure logic is tested directly; the screen tests use prefabs that already exist (history, chat, settings,
    /// navigation HUD), so they run before Tools ▸ UI Canvas ▸ Run Gap Features Setup. No request leaves the editor.
    /// </summary>
    [Category("TestAR")]
    public sealed class GapFeaturesEditModeTests
    {
        private const string KeyPrefix = "GapFeaturesTest_";
        private static readonly string[] SavedKeys = { AppSession.GuestIdKey, LoginSession.AccessTokenKey };

        private readonly Dictionary<string, string> savedPrefs = new Dictionary<string, string>();
        private readonly List<NavigationLogEntry> logged = new List<NavigationLogEntry>();
        private string savedAuthorization;
        private IChatApi originalChatApi;
        private IGuestChatApi originalGuestApi;
        private FakeChatApi chatApi;

        [SetUp]
        public void SetUp()
        {
            foreach (string key in SavedKeys)
            {
                savedPrefs[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
                PlayerPrefs.DeleteKey(key);
            }

            RestClient.DefaultRequestHeaders.TryGetValue("Authorization", out savedAuthorization);
            originalChatApi = ChatServices.Api;
            originalGuestApi = ChatServices.GuestApi;
            chatApi = new FakeChatApi();
            ChatServices.Api = chatApi;
            AppSession.Reset();
            ArNavigationBridge.Reset();
            CampusPlaceInfo.Reset();
            CampusEventCache.Reset();
            NavigationTelemetry.Reset();
            logged.Clear();
            NavigationTelemetry.Sink = logged.Add;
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

            PlayerPrefs.DeleteKey(KeyPrefix + "GUEST_ID");
            PlayerPrefs.Save();
            if (savedAuthorization != null)
            {
                RestClient.DefaultRequestHeaders["Authorization"] = savedAuthorization;
            }
            else
            {
                RestClient.DefaultRequestHeaders.Remove("Authorization");
            }

            ChatServices.Api = originalChatApi;
            ChatServices.GuestApi = originalGuestApi;
            AppSession.Reset();
            ArNavigationBridge.Reset();
            CampusPlaceInfo.Reset();
            CampusEventCache.Reset();
            NavigationTelemetry.Reset();
            ChatState.Clear();
            NavigationManager.pageHistory.Clear();
        }

        // ------------------------------------------------------------------ guest identity

        [Test]
        public void GuestId_WhenFirstAsked_IsAUuidKeptForLaterLaunches()
        {
            string key = KeyPrefix + "GUEST_ID";
            PlayerPrefs.DeleteKey(key);

            string first = AppSession.GetOrCreateGuestId(key);
            string second = AppSession.GetOrCreateGuestId(key);

            Assert.IsTrue(AppSession.IsUuid(first), first);
            Assert.AreEqual(first, second, "made once, then reused");
            Assert.AreEqual(first, PlayerPrefs.GetString(key), "kept in PlayerPrefs");

            PlayerPrefs.SetString(key, "not-a-uuid");
            string replaced = AppSession.GetOrCreateGuestId(key);
            Assert.IsTrue(AppSession.IsUuid(replaced), "a damaged value is replaced");
            Assert.AreNotEqual(first, replaced);
        }

        [Test]
        public void Headers_WhenGuest_SendTheGuestIdAndNeverAStaleToken()
        {
            PlayerPrefs.SetString(LoginSession.AccessTokenKey, "stale-token");

            Dictionary<string, string> signedIn = BackendRequest.Headers();
            Assert.AreEqual("Bearer stale-token", signedIn["Authorization"]);
            Assert.IsFalse(signedIn.ContainsKey(AppSession.GuestIdHeader), "signed-in users are known by their token");

            AppSession.EnterGuestMode();
            Dictionary<string, string> guest = BackendRequest.Headers();

            Assert.IsTrue(AppSession.IsGuest);
            Assert.IsFalse(AppSession.IsSignedIn);
            Assert.IsFalse(guest.ContainsKey("Authorization"));
            Assert.AreEqual(AppSession.GuestId, guest[AppSession.GuestIdHeader]);
            Assert.IsFalse(RestClient.DefaultRequestHeaders.ContainsKey("Authorization"), "the default header is dropped too");

            AppSession.LeaveGuestMode();
            Assert.IsFalse(AppSession.IsGuest);
            Assert.IsTrue(BackendRequest.Headers().ContainsKey("Authorization"));
        }

        [Test]
        public void Url_WhenBuildingAQuery_EscapesAndSkipsEmptyValues()
        {
            string url = BackendRequest.Url("https://x/api/v1/events/upcoming",
                new KeyValuePair<string, string>("buildingId", "a b&c"),
                new KeyValuePair<string, string>("days", null));

            Assert.AreEqual("https://x/api/v1/events/upcoming?buildingId=a%20b%26c", url);
        }

        // ------------------------------------------------------------------ request bodies

        [Test]
        public void JsonBody_WhenWriting_EscapesTextCutsLongTextAndLeavesOutNulls()
        {
            string json = new JsonBody()
                .Add("text", "dòng \"một\"\nhai\\")
                .Add("cut", "abcdef", 3)
                .Add("missing", (string)null)
                .Add("none", (double?)null)
                .Add("number", 1.23456)
                .Add("count", 4)
                .Add("flag", true)
                .ToString();

            Assert.AreEqual("{\"text\":\"dòng \\\"một\\\"\\nhai\\\\\",\"cut\":\"abc\",\"number\":1.235,\"count\":4,\"flag\":true}", json);
            Assert.AreEqual("a", JsonBody.Truncate("a😀", 2), "an emoji is never split");
        }

        [Test]
        public void NavigationLog_WhenSerialized_UsesTheContractFields()
        {
            var start = new NavigationLogEntry
            {
                EventType = NavigationLogEntry.NavigationStart, SessionId = "s1", BuildingId = "b9", DestinationName = "Tòa B9", Query = "ignored",
            };
            Assert.AreEqual(
                "{\"eventType\":\"NavigationStart\",\"sessionId\":\"s1\",\"buildingId\":\"b9\",\"destinationName\":\"Tòa B9\",\"platform\":\"Android\"}",
                start.ToJson("Android"));

            var arrive = new NavigationLogEntry
            {
                EventType = NavigationLogEntry.NavigationArrive, SessionId = "s1", DestinationName = "B9 · B9-104",
                DistanceMeters = 152.4, DurationSeconds = 95d,
            };
            Assert.AreEqual(
                "{\"eventType\":\"NavigationArrive\",\"sessionId\":\"s1\",\"destinationName\":\"B9 · B9-104\",\"platform\":\"iOS\",\"distanceMeters\":152.4,\"durationSeconds\":95}",
                arrive.ToJson("iOS"));

            var search = new NavigationLogEntry { EventType = NavigationLogEntry.Search, Query = "  b9 " };
            Assert.AreEqual("{\"eventType\":\"Search\",\"destinationName\":\"b9\",\"query\":\"b9\",\"platform\":\"Editor\"}", search.ToJson("Editor"),
                "a search without a match sends its query as the destination name");
        }

        [Test]
        public void ClientPlatform_WhenMapped_UsesTheBackendNames()
        {
            Assert.AreEqual("Android", ClientPlatform.From(RuntimePlatform.Android));
            Assert.AreEqual("iOS", ClientPlatform.From(RuntimePlatform.IPhonePlayer));
            Assert.AreEqual("Editor", ClientPlatform.From(RuntimePlatform.OSXEditor));
            Assert.AreEqual("Editor", ClientPlatform.From(RuntimePlatform.WindowsEditor));
            Assert.AreEqual("Other", ClientPlatform.From(RuntimePlatform.WebGLPlayer));
        }

        // ------------------------------------------------------------------ trips

        [Test]
        public void Tracker_WhenATripArrives_LogsStartThenArrivalWithWalkedDistanceAndDuration()
        {
            double now = 100d;
            var entries = new List<NavigationLogEntry>();
            var tracker = new NavigationSessionTracker(entries.Add, () => now, () => "session-1");

            tracker.Start("Tòa B9", "b9", null);
            tracker.UpdateArrived(false);
            tracker.SamplePosition(new Vector3(0f, 0f, 0f));
            tracker.SamplePosition(new Vector3(1f, 5f, 0f));   // height is ignored
            tracker.SamplePosition(new Vector3(1f, 0f, 1f));
            tracker.SamplePosition(new Vector3(20f, 0f, 1f));  // a jump, not a walk
            tracker.SamplePosition(new Vector3(21f, 0f, 1f));
            now = 195d;
            tracker.UpdateArrived(true);
            tracker.UpdateArrived(true);

            Assert.AreEqual(2, entries.Count, "one start, one arrival");
            Assert.AreEqual(NavigationLogEntry.NavigationStart, entries[0].EventType);
            Assert.AreEqual("session-1", entries[0].SessionId);
            Assert.AreEqual("b9", entries[0].BuildingId);
            Assert.IsNull(entries[0].DistanceMeters);
            Assert.AreEqual(NavigationLogEntry.NavigationArrive, entries[1].EventType);
            Assert.AreEqual("session-1", entries[1].SessionId);
            Assert.AreEqual(3d, entries[1].DistanceMeters.Value, 1e-6);
            Assert.AreEqual(95d, entries[1].DurationSeconds.Value, 1e-6);
            Assert.IsFalse(tracker.Active);
        }

        [Test]
        public void Tracker_WhenTheHudStillShowsThePreviousArrival_WaitsBeforeCountingIt()
        {
            double now = 0d;
            var entries = new List<NavigationLogEntry>();
            var tracker = new NavigationSessionTracker(entries.Add, () => now);

            tracker.Start("Thư viện", null, null);
            now = 1d;
            tracker.UpdateArrived(true);
            Assert.IsTrue(tracker.Active, "a stale 'arrived' right after the start is not this trip's arrival");

            now = NavigationSessionTracker.MinSecondsBeforeArrival + 1d;
            tracker.UpdateArrived(true);
            Assert.IsFalse(tracker.Active, "standing at the destination long enough counts");
            Assert.AreEqual(NavigationLogEntry.NavigationArrive, entries[1].EventType);
            Assert.IsNull(entries[1].DistanceMeters, "no walk measured, no distance sent");
        }

        [Test]
        public void Tracker_WhenTheDestinationChangesOrTheUserStops_LogsACancellation()
        {
            var entries = new List<NavigationLogEntry>();
            int next = 0;
            var tracker = new NavigationSessionTracker(entries.Add, () => 0d, () => "s" + ++next);

            tracker.Cancel();
            Assert.IsEmpty(entries, "nothing to cancel");

            tracker.Start("A", null, null);
            tracker.Start("B", null, null);
            tracker.Cancel();
            tracker.Cancel();

            CollectionAssert.AreEqual(
                new[] { "NavigationStart:s1:A", "NavigationCancel:s1:A", "NavigationStart:s2:B", "NavigationCancel:s2:B" },
                entries.ConvertAll(e => e.EventType + ":" + e.SessionId + ":" + e.DestinationName));
        }

        [Test]
        public void SearchLog_WhenTyping_SendsOneSearchOnceTheTextStaysStill()
        {
            var searches = new List<string>();
            var debouncer = new SearchLogDebouncer(searches.Add, 1.5d);

            debouncer.Change("b", 0d);
            debouncer.Tick(0.5d);
            debouncer.Change("b9", 0.6d);
            debouncer.Tick(1.5d);
            Assert.IsEmpty(searches, "still typing");

            debouncer.Tick(2.2d);
            debouncer.Tick(5d);
            CollectionAssert.AreEqual(new[] { "b9" }, searches);

            debouncer.Submit("B9");
            debouncer.Change("   ", 6d);
            debouncer.Tick(10d);
            CollectionAssert.AreEqual(new[] { "b9" }, searches, "the same query and blank text are not sent again");

            debouncer.Submit(" thư viện ");
            CollectionAssert.AreEqual(new[] { "b9", "thư viện" }, searches, "submitting sends at once");

            debouncer.Reset();
            debouncer.Submit("b9");
            Assert.AreEqual(3, searches.Count, "a new visit may search the same text again");
        }

        // ------------------------------------------------------------------ error reports

        [Test]
        public void Throttle_WhenTheSameErrorRepeats_SendsItOncePerMinuteAndAtMostTwentyInAll()
        {
            var throttle = new ErrorReportThrottle();

            Assert.IsTrue(throttle.ShouldReport("boom", 0d));
            Assert.IsFalse(throttle.ShouldReport("boom", 59d));
            Assert.IsTrue(throttle.ShouldReport("other", 59d));
            Assert.IsTrue(throttle.ShouldReport("boom", 60d));

            for (int i = 0; i < 30; i++)
            {
                throttle.ShouldReport("error " + i, 100d);
            }

            Assert.AreEqual(ErrorReportThrottle.DefaultMaxReports, throttle.Sent);
            Assert.IsFalse(throttle.ShouldReport("brand new", 1000d), "the session budget is spent");
        }

        [Test]
        public void ErrorReport_WhenBuilt_KeepsTheLimitsAndSkipsItsOwnFailures()
        {
            Assert.IsTrue(ErrorReport.IsReported(LogType.Exception));
            Assert.IsTrue(ErrorReport.IsReported(LogType.Error));
            Assert.IsTrue(ErrorReport.IsReported(LogType.Assert));
            Assert.IsFalse(ErrorReport.IsReported(LogType.Warning));
            Assert.IsFalse(ErrorReport.IsReported(LogType.Log));
            Assert.AreEqual("Fatal", ErrorReport.LevelOf(LogType.Exception));
            Assert.AreEqual("Error", ErrorReport.LevelOf(LogType.Assert));

            Assert.IsTrue(ErrorReport.IsOwnFailure("[API ERROR] POST https://x/api/v1/error-logs\nError: HTTP/1.1 500"));
            Assert.IsTrue(ErrorReport.IsOwnFailure("[ErrorReporter] Report not sent"));
            Assert.IsFalse(ErrorReport.IsOwnFailure("NullReferenceException: Object reference not set"));

            string json = ErrorReport.ToJson(LogType.Error, new string('m', 1200), new string('s', 9000), "B9NavigationV2/ARPage", "Android", "1.0.3");
            StringAssert.StartsWith("{\"level\":\"Error\",\"message\":\"" + new string('m', ErrorReport.MaxMessageLength) + "\",", json);
            StringAssert.Contains("\"detail\":\"" + new string('s', ErrorReport.MaxDetailLength) + "\",", json);
            StringAssert.EndsWith("\"context\":\"B9NavigationV2/ARPage\",\"platform\":\"Android\",\"appVersion\":\"1.0.3\"}", json);

            Assert.AreEqual("AppShell/Login", ErrorReport.Context("AppShell", "Login"));
            Assert.AreEqual("AppShell", ErrorReport.Context("AppShell", null));
        }

        // ------------------------------------------------------------------ feedback

        [Test]
        public void Feedback_WhenChecked_AsksForStarsAndATopic()
        {
            Assert.AreEqual(FeedbackForm.RatingMissing, FeedbackForm.Validate(0, 1, null));
            Assert.AreEqual(FeedbackForm.CategoryMissing, FeedbackForm.Validate(4, -1, null));
            Assert.AreEqual(FeedbackForm.ContentTooLong, FeedbackForm.Validate(4, 0, new string('x', 2001)));
            Assert.IsNull(FeedbackForm.Validate(5, 4, "  "));
            Assert.AreEqual(5, FeedbackForm.Categories.Count);
            Assert.AreEqual(FeedbackForm.Categories.Count, FeedbackForm.CategoryLabels.Count);
            Assert.AreEqual(0, FeedbackForm.IndexOfCategory("navigation"));
            Assert.AreEqual("Tốt", FeedbackForm.RatingLabel(4));
        }

        [Test]
        public void Feedback_WhenSerialized_UsesTheContractFields()
        {
            Assert.AreEqual(
                "{\"rating\":4,\"category\":\"Navigation\",\"content\":\"Chỉ đường rõ\",\"buildingId\":\"b9\",\"platform\":\"iOS\"}",
                FeedbackForm.ToJson(4, 0, "  Chỉ đường rõ ", "b9", "iOS"));
            Assert.AreEqual("{\"rating\":1,\"category\":\"Other\",\"platform\":\"Android\"}", FeedbackForm.ToJson(1, 4, " ", null, "Android"));
        }

        [Test]
        public void FeedbackLaunch_WhenTaken_IsForgotten()
        {
            FeedbackLaunch.Prepare("Navigation", "b9");
            FeedbackLaunch.Take(out string category, out string building);
            FeedbackLaunch.Take(out string again, out _);

            Assert.AreEqual("Navigation", category);
            Assert.AreEqual("b9", building);
            Assert.IsNull(again);
        }

        // ------------------------------------------------------------------ route history

        [Test]
        public void RouteHistory_WhenFormatted_ShowsVietnamTimeStatusDistanceAndDuration()
        {
            Assert.AreEqual("Đã đến", RouteHistoryFormat.StatusLabel("Arrived"));
            Assert.AreEqual("Đã hủy", RouteHistoryFormat.StatusLabel("Cancelled"));
            Assert.AreEqual("Chưa hoàn tất", RouteHistoryFormat.StatusLabel("Started"));
            Assert.AreEqual("Chưa hoàn tất", RouteHistoryFormat.StatusLabel(null));

            Assert.AreEqual("85 m", RouteHistoryFormat.Distance(84.6));
            Assert.AreEqual("1,2 km", RouteHistoryFormat.Distance(1234));
            Assert.AreEqual(string.Empty, RouteHistoryFormat.Distance(null));
            Assert.AreEqual("45 giây", RouteHistoryFormat.Duration(45));
            Assert.AreEqual("1 phút 35 giây", RouteHistoryFormat.Duration(95));
            Assert.AreEqual("1 giờ 5 phút", RouteHistoryFormat.Duration(3900));

            var item = new RouteHistoryItem { startedAt = "2026-12-15T03:05:00Z", distanceMeters = 152.4, durationSeconds = 95 };
            Assert.AreEqual("15/12/2026 10:05 · 152 m · 1 phút 35 giây", RouteHistoryFormat.Detail(item));
            Assert.AreEqual("16/12/2026 03:30", VietnamTime.FormatDateTime("2026-12-15T20:30:00Z"), "UTC+7 moves past midnight");
            Assert.AreEqual(RouteHistoryFormat.UnnamedDestination, RouteHistoryFormat.Title(new RouteHistoryItem { destinationName = " " }));
        }

        [Test]
        public void RouteHistory_WhenParsed_ReadsNullNumbersAsUnknown()
        {
            const string json = "{\"success\":true,\"data\":[" +
                                "{\"sessionId\":\"s1\",\"destinationName\":\"Tòa B9\",\"buildingId\":\"b9\",\"startedAt\":\"2026-12-15T03:00:00Z\",\"endedAt\":\"2026-12-15T03:02:00Z\",\"status\":\"Arrived\",\"distanceMeters\":152.4,\"durationSeconds\":120}," +
                                "{\"sessionId\":\"s2\",\"destinationName\":\"Thư viện\",\"buildingId\":null,\"startedAt\":\"2026-12-14T03:00:00Z\",\"endedAt\":null,\"status\":\"Started\",\"distanceMeters\":null,\"durationSeconds\":null}" +
                                "],\"message\":null,\"errorCode\":null}";

            List<RouteHistoryItem> items = RouteHistoryParser.Parse(json);

            Assert.AreEqual(2, items.Count);
            Assert.AreEqual(152.4, items[0].Distance.Value, 1e-6);
            Assert.AreEqual("Arrived", items[0].status);
            Assert.IsNull(items[1].Distance);
            Assert.IsNull(items[1].Duration);
            Assert.IsNull(RouteHistoryParser.Parse("{\"success\":false,\"data\":null}"));
            Assert.IsNull(RouteHistoryParser.Parse("not json"));
        }

        // ------------------------------------------------------------------ events

        private const string EventsJson = "{\"success\":true,\"data\":[" +
            "{\"id\":\"e1\",\"title\":\"Ngày hội việc làm\",\"buildingId\":\"b9\",\"buildingName\":\"Tòa B9\",\"roomCode\":\"104\",\"startTime\":\"2026-12-15T01:00:00Z\",\"endTime\":\"2026-12-15T03:30:00Z\",\"status\":\"Published\",\"isHappeningNow\":true}," +
            "{\"id\":\"e2\",\"title\":\"Hội thảo AI\",\"buildingId\":\"a5\",\"buildingName\":\"Tòa A5\",\"locationNote\":\"Sảnh tầng trệt\",\"startTime\":\"2026-12-16T09:00:00Z\",\"endTime\":\"2026-12-17T02:00:00Z\",\"status\":\"Published\",\"isHappeningNow\":false}" +
            "]}";

        [Test]
        public void Events_WhenParsed_FormatTimesInVietnamAndMarkTheRunningOnes()
        {
            List<CampusEvent> events = CampusEventParser.Parse(EventsJson);

            Assert.AreEqual(2, events.Count);
            Assert.AreEqual("15/12 08:00 – 10:30", CampusEventFormat.TimeRange(events[0]));
            Assert.AreEqual("16/12 16:00 – 17/12 09:00", CampusEventFormat.TimeRange(events[1]));
            Assert.AreEqual("Tòa B9 · Phòng 104", CampusEventFormat.Place(events[0]));
            Assert.AreEqual("16/12 16:00 – 17/12 09:00 · Tòa A5 · Sảnh tầng trệt", CampusEventFormat.Detail(events[1]));
            StringAssert.Contains(CampusEventFormat.HappeningNowLabel, CampusEventFormat.Section(events));
            Assert.AreEqual(string.Empty, CampusEventFormat.Section(new List<CampusEvent>()));
        }

        [Test]
        public void EventCache_WhenAskedForABuilding_MatchesByIdOrName()
        {
            CampusEventCache.Set(CampusEventParser.Parse(EventsJson));

            Assert.AreEqual("e1", CampusEventCache.ForBuilding("b9", null)[0].id);
            Assert.AreEqual("e1", CampusEventCache.ForBuilding(null, "B9")[0].id, "\"B9\" names \"Tòa B9\"");
            Assert.IsEmpty(CampusEventCache.ForBuilding("zz", "Tòa C1"));
        }

        [Test]
        public void PlaceInfo_WhenTheBuildingHasEvents_ListsThemUnderItsDescription()
        {
            CampusPlaceInfo.Update(new[] { new B9RemoteCampusPlace("b9", "Tòa B9", null, null, "Nhà học khoa.") });
            CampusEventCache.Set(CampusEventParser.Parse(EventsJson));

            string text = NavigationHudUI.PlaceInfoText("[Trong] B9 · B9-104");

            StringAssert.StartsWith("Nhà học khoa.\n\n", text);
            StringAssert.Contains("Ngày hội việc làm", text);
            StringAssert.DoesNotContain("Hội thảo AI", text);
            Assert.AreEqual("b9", CampusPlaceInfo.BuildingIdForDestination("[Ngoài] Tòa B9"));
            Assert.AreEqual("Tòa B9", CampusPlaceInfo.BuildingName("b9"));
        }

        // ------------------------------------------------------------------ destinations

        private static readonly List<string> Choices = new List<string>
        {
            "[Ngoài] Tòa B9", "[Ngoài] Thư viện", "[Ngoài] Nhà thi đấu Đa năng", "[Trong] B9 · B9-104", "[Trong] B10 · B10-201",
        };

        [Test]
        public void Destinations_WhenSearched_IgnoreCaseAndAccents()
        {
            CollectionAssert.AreEqual(new[] { "[Ngoài] Thư viện" }, DestinationChoices.Search(Choices, "thu vien"));
            CollectionAssert.AreEqual(new[] { "[Ngoài] Nhà thi đấu Đa năng" }, DestinationChoices.Search(Choices, "da nang"));
            CollectionAssert.AreEqual(new[] { "[Ngoài] Tòa B9" }, DestinationChoices.Search(Choices, " TOA b9 "));
            CollectionAssert.AreEqual(new[] { "[Ngoài] Tòa B9", "[Trong] B9 · B9-104" }, DestinationChoices.Search(Choices, "b9"),
                "B10 rooms do not match \"b9\"");
            Assert.AreEqual(Choices.Count, DestinationChoices.Search(Choices, "").Count, "no text lists everything");
            Assert.AreEqual("toa d1", DestinationChoices.Fold("  Tòa  Đ1! "));
        }

        [Test]
        public void Destinations_WhenFoundAgain_UseTheNameThenTheBuilding()
        {
            Assert.AreEqual("Tòa B9", DestinationChoices.DisplayName("[Ngoài] Tòa B9"));
            Assert.AreEqual("B9 · B9-104", DestinationChoices.DisplayName("[Trong] B9 · B9-104"));

            Assert.AreEqual("[Trong] B9 · B9-104", DestinationChoices.Find(Choices, "b9 · b9-104", null));
            Assert.AreEqual("[Ngoài] Tòa B9", DestinationChoices.Find(Choices, "Tòa B9 (cũ)", "id-b9", id => id == "id-b9" ? "Tòa B9" : null),
                "renamed on the admin page: found by its building id");
            Assert.AreEqual("[Ngoài] Tòa B9", DestinationChoices.FindBuilding(Choices, "b9"));
            Assert.IsNull(DestinationChoices.Find(Choices, "Tòa Z", null, _ => null));
            Assert.IsNull(DestinationChoices.FindBuilding(Choices, "B10"), "B10 has rooms here but no outdoor entry");
        }

        [Test]
        public void Bridge_WhenANavigationIsRequested_KeepsItUntilTaken()
        {
            int raised = 0;
            ArNavigationBridge.NavigationRequested += () => raised++;

            ArNavigationBridge.RequestNavigation("[Ngoài] Thư viện");
            ArNavigationBridge.RequestNavigation(" ");

            Assert.AreEqual(1, raised);
            Assert.AreEqual("[Ngoài] Thư viện", ArNavigationBridge.TakePendingNavigation());
            Assert.IsNull(ArNavigationBridge.TakePendingNavigation());
        }

        // ------------------------------------------------------------------ guest chat

        [Test]
        public void GuestChat_WhenParsingTheAnswer_ReadsDataReply()
        {
            Assert.AreEqual("Tòa B9 ở cổng 1.", RestGuestChatApi.ParseReply("{\"success\":true,\"data\":{\"reply\":\"Tòa B9 ở cổng 1.\"}}"));
            Assert.IsNull(RestGuestChatApi.ParseReply("{\"success\":false,\"data\":null,\"errorCode\":\"RATE_LIMITED\"}"));
            Assert.IsNull(RestGuestChatApi.ParseReply(""));
        }

        [Test]
        public void GuestChat_WhenParsingTheAnswer_ReadsTheNavigation()
        {
            const string directions = "{\"success\":true,\"data\":{\"reply\":\"Mình sẽ dẫn bạn tới tòa B9.\","
                                      + "\"navigation\":{\"buildingId\":\"b9\",\"building\":\"B9\",\"room\":null,\"label\":\"tòa B9\"}}}";

            ChatNavigation navigation = RestGuestChatApi.ParseNavigation(directions);
            Assert.AreEqual("B9", navigation.building);
            Assert.AreEqual("b9", navigation.buildingId);
            Assert.AreEqual("tòa B9", navigation.label);
            Assert.AreEqual("Mình sẽ dẫn bạn tới tòa B9.", RestGuestChatApi.ParseReply(directions));
            Assert.IsNull(RestGuestChatApi.ParseNavigation("{\"success\":true,\"data\":{\"reply\":\"B9 ở cơ sở 1.\",\"navigation\":null}}"));
            Assert.IsNull(RestGuestChatApi.ParseNavigation("{\"success\":true,\"data\":{\"reply\":\"B9 ở cơ sở 1.\"}}"));
            Assert.IsNull(RestGuestChatApi.ParseNavigation(""));
        }

        [Test]
        public void Chat_FindDestinationChoice_PrefersTheRoomIndoorsThenTheBuilding()
        {
            var choices = new[] { "[Ngoài] Tòa B9", "[Trong] B9 · B9-104", "[Ngoài] Thư viện", "[Ngoài] Tòa C6" };

            Assert.AreEqual("[Trong] B9 · B9-104",
                ChatUI.FindDestinationChoice(choices, new ChatNavigation { building = "B9", room = "B9-104" }));
            Assert.AreEqual("[Ngoài] Tòa B9",
                ChatUI.FindDestinationChoice(choices, new ChatNavigation { building = "B9", room = "B9-301" }), "a room not offered indoors");
            Assert.AreEqual("[Ngoài] Tòa C6",
                ChatUI.FindDestinationChoice(choices, new ChatNavigation { building = "C6", room = "C6-PM5" }));
            Assert.AreEqual("[Ngoài] Thư viện", ChatUI.FindDestinationChoice(choices, new ChatNavigation { building = "Thư viện" }));
            Assert.IsNull(ChatUI.FindDestinationChoice(choices, new ChatNavigation { building = "Hồ bơi" }));
            Assert.IsNull(ChatUI.FindDestinationChoice(choices, new ChatNavigation()));
            Assert.IsNull(ChatUI.FindDestinationChoice(Array.Empty<string>(), new ChatNavigation { building = "B9" }));
        }

        [Test]
        public void Chat_WhenTheAssistantOffersDirections_ItsButtonOpensGuidanceThere()
        {
            var guestApi = new FakeGuestChatApi
            {
                Reply = "Mình sẽ dẫn bạn tới tòa B9.",
                Navigation = new ChatNavigation { buildingId = "b9", building = "B9", label = "tòa B9" },
            };
            ChatServices.GuestApi = guestApi;
            AppSession.EnterGuestMode();
            ArNavigationBridge.PublishDestinationChoices(new[] { "[Ngoài] Thư viện", "[Ngoài] Tòa B9" });
            using (var harness = new PageHarness(UiCanvasHomeBuilder.ChatName, KeyPrefix))
            {
                ChatState.Current = new ChatHistoryItem { header = ChatUI.GuestTitle };
                var page = harness.Open<ChatUI>();
                harness.Find<TMP_InputField>("Content/InputBox/Input").text = "Chỉ đường tới B9";
                harness.Click("Content/SendButton");

                Assert.AreEqual(2, page.Bubbles.Count);
                Assert.AreEqual(1, page.NavigateButtons.Count);
                GameObject pill = page.NavigateButtons[0];
                Assert.AreEqual(page.Bubbles[1].transform.GetSiblingIndex() + 1, pill.transform.GetSiblingIndex(), "right under the reply");
                Assert.AreEqual(string.Format(ChatUI.NavigateLabelFormat, "tòa B9"), pill.GetComponent<UiChatBubble>().Text);
                Assert.AreEqual(UiTheme.Primary, pill.GetComponentInChildren<Image>().color);

                pill.GetComponentInChildren<Button>().onClick.Invoke();

                Assert.AreEqual("[Ngoài] Tòa B9", ArNavigationBridge.TakePendingNavigation());
            }
        }

        [Test]
        public void Chat_WhenTheOfferedPlaceIsNotOnTheMap_SaysSoInsteadOfGuiding()
        {
            ChatServices.GuestApi = new FakeGuestChatApi { Navigation = new ChatNavigation { building = "Hồ bơi" } };
            AppSession.EnterGuestMode();
            using (var harness = new PageHarness(UiCanvasHomeBuilder.ChatName, KeyPrefix))
            {
                ChatState.Current = new ChatHistoryItem { header = ChatUI.GuestTitle };
                var page = harness.Open<ChatUI>();
                harness.Find<TMP_InputField>("Content/InputBox/Input").text = "Chỉ đường tới hồ bơi";
                harness.Click("Content/SendButton");

                page.NavigateButtons[0].GetComponentInChildren<Button>().onClick.Invoke();

                Assert.IsNull(ArNavigationBridge.PendingNavigation);
                Assert.AreEqual(ChatUI.NavigationUnavailable, page.Bubbles[page.Bubbles.Count - 1].Text);
            }
        }

        [Test]
        public void Chat_AReplyWithoutAPlace_HasNoButton()
        {
            ChatServices.GuestApi = new FakeGuestChatApi();
            AppSession.EnterGuestMode();
            using (var harness = new PageHarness(UiCanvasHomeBuilder.ChatName, KeyPrefix))
            {
                ChatState.Current = new ChatHistoryItem { header = ChatUI.GuestTitle };
                var page = harness.Open<ChatUI>();
                harness.Find<TMP_InputField>("Content/InputBox/Input").text = "Thư viện ở đâu?";
                harness.Click("Content/SendButton");

                Assert.IsEmpty(page.NavigateButtons);
            }
        }

        // ------------------------------------------------------------------ screens (existing prefabs)

        [Test]
        public void Chat_WhenAGuestAsks_UsesTheGuestAssistantAndStoresNothing()
        {
            var guestApi = new FakeGuestChatApi();
            ChatServices.GuestApi = guestApi;
            AppSession.EnterGuestMode();
            using (var harness = new PageHarness(UiCanvasHomeBuilder.ChatName, KeyPrefix))
            {
                ChatState.Current = new ChatHistoryItem { header = ChatUI.GuestTitle };
                var page = harness.Open<ChatUI>();

                harness.Find<TMP_InputField>("Content/InputBox/Input").text = " Thư viện ở đâu? ";
                harness.Click("Content/SendButton");

                CollectionAssert.AreEqual(new[] { "Thư viện ở đâu?" }, guestApi.Asked);
                Assert.IsEmpty(chatApi.Sent, "the signed-in chat is not used");
                Assert.AreEqual(2, page.Bubbles.Count);
                Assert.AreEqual(guestApi.Reply, page.Bubbles[1].Text);
            }
        }

        [Test]
        public void Chat_TypingDots_CycleOneTwoThreeDots()
        {
            float step = ChatUI.TypingStepSeconds;
            Assert.AreEqual(".", ChatUI.TypingDots(0f));
            Assert.AreEqual(".", ChatUI.TypingDots(step * 0.9f));
            Assert.AreEqual("..", ChatUI.TypingDots(step * 1.1f));
            Assert.AreEqual("...", ChatUI.TypingDots(step * 2.1f));
            Assert.AreEqual(".", ChatUI.TypingDots(step * 3.1f), "starts again after three dots");
            Assert.AreEqual("...", ChatUI.TypingDots(step * 32.5f));
            Assert.AreEqual(".", ChatUI.TypingDots(-1f));
        }

        [Test]
        public void Chat_WhileWaitingForTheAnswer_ShowsThinkingDotsThenTheAnswer()
        {
            var guestApi = new FakeGuestChatApi { Hold = true };
            ChatServices.GuestApi = guestApi;
            AppSession.EnterGuestMode();
            using (var harness = new PageHarness(UiCanvasHomeBuilder.ChatName, KeyPrefix))
            {
                ChatState.Current = new ChatHistoryItem { header = ChatUI.GuestTitle };
                var page = harness.Open<ChatUI>();

                harness.Find<TMP_InputField>("Content/InputBox/Input").text = "Thư viện ở đâu?";
                harness.Click("Content/SendButton");

                Assert.IsNotNull(page.TypingBubble, "a thinking bubble while the assistant answers");
                Assert.IsTrue(page.TypingBubble.gameObject.activeSelf);
                Assert.AreEqual(".", page.TypingBubble.Text);
                Assert.AreEqual(1, page.Bubbles.Count, "the thinking bubble is not a message");
                Assert.AreEqual(page.Bubbles[0].transform.GetSiblingIndex() + 1, page.TypingBubble.transform.GetSiblingIndex());

                guestApi.PendingReply(guestApi.Reply, null);

                Assert.IsNull(page.TypingBubble);
                Assert.AreEqual(2, page.Bubbles.Count);
                Assert.AreEqual(guestApi.Reply, page.Bubbles[1].Text);
                Assert.AreEqual(0, harness.Root.GetComponentsInChildren<UiChatBubble>(true).Count(b => b.name == "Typing"));
            }
        }

        [Test]
        public void Chat_WhenTheAnswerFails_TheThinkingBubbleGivesWayToTheError()
        {
            var guestApi = new FakeGuestChatApi { Hold = true };
            ChatServices.GuestApi = guestApi;
            AppSession.EnterGuestMode();
            using (var harness = new PageHarness(UiCanvasHomeBuilder.ChatName, KeyPrefix))
            {
                ChatState.Current = new ChatHistoryItem { header = ChatUI.GuestTitle };
                var page = harness.Open<ChatUI>();
                harness.Find<TMP_InputField>("Content/InputBox/Input").text = "B9";
                harness.Click("Content/SendButton");

                LogAssert.Expect(LogType.Warning, "[ChatUI] Could not ask as a guest (429): slow down");
                guestApi.PendingError(429, "slow down");

                Assert.IsNull(page.TypingBubble);
                Assert.AreEqual(ChatUI.TooManyQuestions, page.Bubbles[1].Text);
            }
        }

        [Test]
        public void History_WhenAGuestOpensIt_AsksToSignInInsteadOfLoading()
        {
            chatApi.Histories = new List<ChatHistoryItem> { FakeChatApi.Item("c1", "Không được hiện", DateTime.Now) };
            AppSession.EnterGuestMode();
            using (var harness = new PageHarness(UiCanvasHomeBuilder.HistoryName, KeyPrefix))
            {
                harness.Open<HistoryUI>();

                Assert.IsEmpty(harness.Root.GetComponentsInChildren<UiHistoryRow>(false));
                Assert.AreEqual(HistoryUI.GuestMessage, harness.Find<TMP_Text>("Content/EmptyLabel").text);
                Assert.IsTrue(harness.Find<UiModal>("ConfirmSheet").IsVisible);
                Assert.AreEqual(SignInGate.Title, harness.Find<TMP_Text>("ConfirmSheet/Panel/Title").text);

                LogAssert.Expect(LogType.Log, "[SignInGate] Login screen is not available.");
                harness.Click("ConfirmSheet/Panel/ConfirmButton");
            }
        }

        [Test]
        public void Settings_WhenAGuestOpensAnAccountEntry_AsksToSignIn()
        {
            AppSession.EnterGuestMode();
            using (var harness = new PageHarness(UiCanvasSettingsBuilder.SettingsName, KeyPrefix))
            {
                harness.Open<SettingsUI>();
                Assert.AreEqual(SettingsUI.GuestSignInLabel, harness.Find<TMP_Text>("Content/LogoutButton/Label").text);

                harness.Click("Content/ProfileButton");

                Assert.IsTrue(harness.Find<UiModal>("ConfirmSheet").IsVisible);
                Assert.AreEqual(SignInGate.Title, harness.Find<TMP_Text>("ConfirmSheet/Panel/Title").text);
                Assert.AreEqual(UiTheme.TextTitle, harness.Find<TMP_Text>("ConfirmSheet/Panel/Title").color, "not the red logout title");
            }
        }

        [Test]
        public void NavigationHud_WhenTripsStartAndEnd_LogsEachStep()
        {
            using (var harness = OpenHud(out NavigationHudUI hud, out FakeNavigationHudModel model))
            {
                CampusPlaceInfo.Update(new[] { new B9RemoteCampusPlace("b9", "Tòa B9", null, null) });

                harness.Click("Content/DestinationPanel/StartButton");
                Assert.AreEqual(NavigationLogEntry.NavigationStart, logged[0].EventType);
                Assert.AreEqual("B9 · B9-104", logged[0].DestinationName);
                Assert.AreEqual("b9", logged[0].BuildingId, "the room's building id from the campus map");

                string arrivedAt = null;
                ArNavigationBridge.Arrived += (name, building) => arrivedAt = name;
                model.State.Arrived = false;
                model.RaiseChanged();
                model.State.Arrived = true;
                model.RaiseChanged();
                Assert.AreEqual(NavigationLogEntry.NavigationArrive, logged[1].EventType);
                Assert.AreEqual(logged[0].SessionId, logged[1].SessionId);
                Assert.AreEqual("B9 · B9-104", arrivedAt, "the app shell hears about the arrival");

                model.State.Arrived = false;
                harness.Click("Content/DestinationPanel/DestinationField");
                harness.Find<UiOptionColumn>("Content/PickerSheet/Panel/Columns/Column1").Select(2, false);
                harness.Click("Content/PickerSheet/Panel/DoneButton");
                harness.Click("Content/DestinationPanel/Actions/CancelButton");

                CollectionAssert.AreEqual(
                    new[] { "NavigationStart", "NavigationArrive", "NavigationStart", "NavigationCancel" },
                    logged.ConvertAll(e => e.EventType));
                Assert.AreEqual("Thư viện", logged[3].DestinationName);
                Assert.AreNotEqual(logged[0].SessionId, logged[2].SessionId, "a new trip, a new session");
            }
        }

        [Test]
        public void NavigationHud_WhenAnAppPageAsksForADestination_GuidesThere()
        {
            using (OpenHud(out NavigationHudUI hud, out FakeNavigationHudModel model))
            {
                ArNavigationBridge.RequestNavigation("[Ngoài] Thư viện");
                hud.Render();

                CollectionAssert.AreEqual(new[] { "select:[Ngoài] Thư viện" }, model.Commands);
                Assert.IsNull(ArNavigationBridge.PendingNavigation, "taken once");
                Assert.AreEqual("Thư viện", logged[0].DestinationName);
                CollectionAssert.AreEqual(model.Choices, ArNavigationBridge.DestinationChoices, "the list is published for the app pages");

                ArNavigationBridge.RequestNavigation("[Ngoài] Thư viện");
                hud.Render();
                CollectionAssert.AreEqual(new[] { "select:[Ngoài] Thư viện", "start" }, model.Commands, "the same destination starts again");
            }
        }

        private static PageHarness OpenHud(out NavigationHudUI hud, out FakeNavigationHudModel model)
        {
            var harness = new PageHarness(UiCanvasNavigationHudBuilder.HudName, KeyPrefix);
            UiCanvasPreviewRenderer.FitNestedCanvas(harness.Root);
            PageHarness.Wake(harness.Root);
            hud = harness.Root.GetComponent<NavigationHudUI>();
            model = new FakeNavigationHudModel();
            hud.Bind(model);
            return harness;
        }

        private sealed class FakeGuestChatApi : IGuestChatApi
        {
            public readonly List<string> Asked = new List<string>();
            public string Reply = "Thư viện ở cạnh tòa B9.";
            /// <summary>When set, the answer waits until the test calls <see cref="PendingReply"/> or <see cref="PendingError"/>.</summary>
            public bool Hold;
            public ChatNavigation Navigation;
            public Action<string, ChatNavigation> PendingReply;
            public Action<long, string> PendingError;

            public void Ask(string message, Action<string, ChatNavigation> onReply, Action<long, string> onError)
            {
                Asked.Add(message);
                if (Hold)
                {
                    PendingReply = onReply;
                    PendingError = onError;
                    return;
                }

                onReply(Reply, Navigation);
            }
        }
    }
}
#endif
