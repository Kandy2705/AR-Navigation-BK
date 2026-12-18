using System;
using System.Collections.Generic;
using Game.Features.Auth;
using Game.Features.Home;
using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Chat
{
    /// <summary>One conversation: bubbles for the user's questions (purple, right) and the assistant's answers (gray, left).</summary>
    public class ChatUI : UiPage
    {
        public const string DefaultTitle = "Chatbot";
        public const string FailedReply = "Xin lỗi, hệ thống đang gặp lỗi. Vui lòng thử lại sau.";
        public const string EmptyReply = "(không có nội dung)";
        public const string GuestTitle = "Trợ lý ảo";
        public const string TooManyQuestions = "Bạn hỏi hơi nhanh, vui lòng đợi một chút rồi thử lại.";
        public const string NavigateLabelFormat = "Chỉ đường tới {0}  ›";
        public const string NavigationUnavailable =
            "Mình chưa mở được dẫn đường tới nơi này. Bạn hãy mở trang AR rồi chọn điểm đến trong ô tìm kiếm nhé.";

        /// <summary>The "thinking" bubble shows ".", "..", "..." in turn, one step per this many seconds.</summary>
        public const float TypingStepSeconds = 0.4f;

        [SerializeField] private Button backButton;
        [SerializeField] private TMP_Text titleLabel;
        [SerializeField] private ScrollRect scroll;
        [SerializeField] private RectTransform messageContent;
        [SerializeField] private UiChatBubble userBubble;
        [SerializeField] private UiChatBubble botBubble;
        [SerializeField] private TMP_InputField input;
        [SerializeField] private Button sendButton;

        private readonly List<UiChatBubble> bubbles = new List<UiChatBubble>();
        private bool sending;
        private UiChatBubble typingBubble;
        private float typingStartedAt;
        private readonly List<GameObject> navigateButtons = new List<GameObject>();

        public IReadOnlyList<UiChatBubble> Bubbles => bubbles;

        /// <summary>The assistant's "thinking" bubble while a reply is awaited; null otherwise. Not in <see cref="Bubbles"/>.</summary>
        public UiChatBubble TypingBubble => typingBubble;

        /// <summary>"Chỉ đường tới …" buttons under the replies that offered a place, oldest first.</summary>
        public IReadOnlyList<GameObject> NavigateButtons => navigateButtons;

        /// <summary>
        /// The guidance overlay's label for the offered place: the room when it is offered indoors ("[Trong] B9 · B9-104"),
        /// else the building ("[Ngoài] Tòa B9", by name then by id). Null when the overlay does not offer it.
        /// </summary>
        public static string FindDestinationChoice(IReadOnlyList<string> choices, ChatNavigation navigation)
        {
            if (!ChatNavigation.HasPlace(navigation) || choices == null || choices.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(navigation.room))
            {
                foreach (string choice in DestinationChoices.Search(choices, navigation.room))
                {
                    if (!DestinationChoices.IsOutdoor(choice))
                    {
                        return choice;
                    }
                }
            }

            return DestinationChoices.FindBuilding(choices, navigation.building)
                   ?? DestinationChoices.Find(choices, null, navigation.buildingId);
        }

        /// <summary>"." → ".." → "..." → "." … for the time since the question was sent.</summary>
        public static string TypingDots(float elapsedSeconds)
        {
            int step = Mathf.Max(0, Mathf.FloorToInt(elapsedSeconds / TypingStepSeconds));
            return new string('.', 1 + step % 3);
        }

        private void Awake()
        {
            userBubble.gameObject.SetActive(false);
            botBubble.gameObject.SetActive(false);
            backButton.onClick.AddListener(GoBack);
            sendButton.onClick.AddListener(Send);
            input.onSubmit.AddListener(_ => Send());
        }

        private void Update()
        {
            if (typingBubble == null)
            {
                return;
            }

            string dots = TypingDots(Time.unscaledTime - typingStartedAt);
            if (typingBubble.Text != dots)
            {
                typingBubble.SetText(dots);
            }
        }

        protected override void OnShow()
        {
            sending = false;
            sendButton.interactable = true;
            input.text = string.Empty;
            ClearBubbles();

            ChatHistoryItem session = ChatState.Current;
            titleLabel.text = string.IsNullOrWhiteSpace(session?.header) ? DefaultTitle : session.header;
            if (session?.messages != null)
            {
                foreach (ChatMessage message in session.messages)
                {
                    string text = message?.GetContent();
                    if (!string.IsNullOrEmpty(text))
                    {
                        AddBubble(text, ChatMessages.IsFromUser(message));
                    }
                }
            }
        }

        private void Send()
        {
            string text = input.text.Trim();
            if (sending || text.Length == 0)
            {
                return;
            }

            AddBubble(text, true);
            input.text = string.Empty;
            Remember(ChatMessages.FromUser(text));

            sending = true;
            sendButton.interactable = false;
            ShowTyping();
            if (AppSession.IsGuest)
            {
                AskAsGuest(text);
                return;
            }

            ChatServices.Api.Send(
                text,
                ChatState.Current?.id,
                reply =>
                {
                    string answer = reply?.GetContent();
                    AddBubble(string.IsNullOrEmpty(answer) ? EmptyReply : answer, false);
                    AddNavigateButton(reply?.navigation);
                    if (reply != null)
                    {
                        Remember(reply);
                    }

                    Done();
                },
                (code, message) =>
                {
                    Debug.LogWarning($"[ChatUI] Could not send the question ({code}): {message}");
                    AddBubble(FailedReply, false);
                    Done();
                    if (code == 401 && Navigation != null)
                    {
                        Navigation.Navigate(PageID.Login, true);
                    }
                });
        }

        /// <summary>Guests ask through /guest/chat: one answer per question, nothing saved.</summary>
        private void AskAsGuest(string text)
        {
            ChatServices.GuestApi.Ask(
                text,
                (answer, navigation) =>
                {
                    string reply = string.IsNullOrWhiteSpace(answer) ? EmptyReply : answer;
                    AddBubble(reply, false);
                    AddNavigateButton(navigation);
                    Remember(new ChatMessage { contact_person = "assistant", content = reply });
                    Done();
                },
                (code, message) =>
                {
                    Debug.LogWarning($"[ChatUI] Could not ask as a guest ({code}): {message}");
                    AddBubble(code == 429 ? TooManyQuestions : FailedReply, false);
                    Done();
                });
        }

        private void Done()
        {
            sending = false;
            sendButton.interactable = true;
        }

        /// <summary>A purple "Chỉ đường tới …" pill under the reply; tapping it opens AR guidance to the place.</summary>
        private void AddNavigateButton(ChatNavigation navigation)
        {
            if (!ChatNavigation.HasPlace(navigation))
            {
                return;
            }

            UiChatBubble pill = Instantiate(botBubble, messageContent);
            pill.gameObject.SetActive(true);
            pill.name = "NavigateButton" + (navigateButtons.Count + 1);
            string place = string.IsNullOrWhiteSpace(navigation.label) ? navigation.building : navigation.label;
            pill.SetText(string.Format(NavigateLabelFormat, place.Trim()));

            Image background = pill.GetComponentInChildren<Image>(true);
            Button button = background.gameObject.AddComponent<Button>();
            background.color = UiTheme.Primary;
            background.raycastTarget = true;
            button.targetGraphic = background;
            ChatNavigation offered = navigation;
            button.onClick.AddListener(() => NavigateTo(offered));
            navigateButtons.Add(pill.gameObject);

            LayoutRebuilder.ForceRebuildLayoutImmediate(messageContent);
            scroll.verticalNormalizedPosition = 0f;
        }

        private void NavigateTo(ChatNavigation navigation)
        {
            string choice = FindDestinationChoice(ArNavigationBridge.DestinationChoices, navigation);
            if (choice == null)
            {
                AddBubble(NavigationUnavailable, false);
                return;
            }

            ArNavigationBridge.RequestNavigation(choice);
            UiBottomNav.Navigate(Navigation, UiBottomNav.ArTab);
        }

        private void ShowTyping()
        {
            HideTyping();
            typingBubble = Instantiate(botBubble, messageContent);
            typingBubble.gameObject.SetActive(true);
            typingBubble.name = "Typing";
            typingStartedAt = Time.unscaledTime;
            typingBubble.SetText(TypingDots(0f));
            LayoutRebuilder.ForceRebuildLayoutImmediate(messageContent);
            scroll.verticalNormalizedPosition = 0f;
        }

        private void HideTyping()
        {
            if (typingBubble != null)
            {
                UiGameObjects.Discard(typingBubble.gameObject);
            }

            typingBubble = null;
        }

        private static void Remember(ChatMessage message)
        {
            ChatHistoryItem session = ChatState.Current;
            if (session == null)
            {
                return;
            }

            if (session.messages == null)
            {
                session.messages = new List<ChatMessage>();
            }

            session.messages.Add(message);
        }

        private void AddBubble(string text, bool fromUser)
        {
            if (!fromUser)
            {
                HideTyping(); // the answer takes the place of the "thinking" bubble
            }

            UiChatBubble bubble = Instantiate(fromUser ? userBubble : botBubble, messageContent);
            bubble.gameObject.SetActive(true);
            bubble.name = (fromUser ? "User" : "Bot") + (bubbles.Count + 1);
            bubble.SetText(text);
            bubbles.Add(bubble);

            LayoutRebuilder.ForceRebuildLayoutImmediate(messageContent);
            scroll.verticalNormalizedPosition = 0f;
        }

        private void ClearBubbles()
        {
            HideTyping();
            foreach (GameObject button in navigateButtons)
            {
                UiGameObjects.Discard(button);
            }

            navigateButtons.Clear();
            foreach (UiChatBubble bubble in bubbles)
            {
                if (bubble != null)
                {
                    UiGameObjects.Discard(bubble.gameObject);
                }
            }

            bubbles.Clear();
        }
    }
}
