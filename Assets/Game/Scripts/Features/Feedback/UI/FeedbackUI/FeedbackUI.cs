using Game.Foundation.Net;
using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Feedback
{
    /// <summary>
    /// "Gửi góp ý": a 1-5 star rating, a topic (chỉ đường, trợ lý ảo, nội dung, ứng dụng, khác) and optional text up to
    /// 2000 characters, sent to POST /feedback. Open to guests; reached from Settings and offered once after arriving.
    /// </summary>
    public class FeedbackUI : UiPage
    {
        public const string SuccessTitle = "Cảm ơn bạn!";
        public const string SuccessMessage = "Góp ý của bạn đã được gửi.\nChúng tôi sẽ xem xét sớm nhất.";
        public const string FailedMessage = "Không gửi được góp ý, vui lòng thử lại";
        public const string RateLimitedMessage = "Bạn gửi góp ý hơi nhanh, vui lòng thử lại sau ít phút";

        [SerializeField] private Button backButton;
        [SerializeField] private UiStarRating starRating;
        [SerializeField] private TMP_Text ratingLabel;
        [SerializeField] private UiChipRow categoryChips;
        [SerializeField] private TMP_InputField contentInput;
        [SerializeField] private TMP_Text counterLabel;
        [SerializeField] private TMP_Text errorLabel;
        [SerializeField] private Button sendButton;
        [SerializeField] private UiBusyOverlay busy;
        [SerializeField] private UiStatusOverlay successOverlay;
        [SerializeField, Min(0f)] private float successSeconds = 1.5f;

        private string buildingId;
        private bool sending;

        public int Rating => starRating.Value;

        public int CategoryIndex => categoryChips.Selected;

        private void Awake()
        {
            backButton.onClick.AddListener(GoBack);
            sendButton.onClick.AddListener(Send);
            starRating.Changed += _ => RenderRating();
            categoryChips.Changed += _ => errorLabel.ShowMessage(null);
            contentInput.characterLimit = FeedbackForm.MaxContentLength;
            contentInput.onValueChanged.AddListener(_ => RenderCounter());
        }

        protected override void OnShow()
        {
            FeedbackLaunch.Take(out string category, out buildingId);
            sending = false;
            sendButton.interactable = true;
            busy.Hide();
            successOverlay.Hide();
            errorLabel.ShowMessage(null);
            starRating.Set(0, false);
            categoryChips.SetOptions(new System.Collections.Generic.List<string>(FeedbackForm.CategoryLabels), FeedbackForm.IndexOfCategory(category));
            contentInput.SetTextWithoutNotify(string.Empty);
            RenderRating();
            RenderCounter();
        }

        public void Send()
        {
            if (sending)
            {
                return;
            }

            string content = contentInput.text;
            string problem = FeedbackForm.Validate(starRating.Value, categoryChips.Selected, content);
            if (problem != null)
            {
                errorLabel.ShowMessage(problem);
                return;
            }

            errorLabel.ShowMessage(null);
            sending = true;
            sendButton.interactable = false;
            busy.Show();
            string json = FeedbackForm.ToJson(starRating.Value, categoryChips.Selected, content, buildingId, ClientPlatform.Current);
            FeedbackServices.Api.Send(
                json,
                () =>
                {
                    Finish();
                    successOverlay.ShowThen(SuccessTitle, SuccessMessage, successSeconds, GoBack);
                },
                (code, message) =>
                {
                    Debug.LogWarning($"[FeedbackUI] Feedback not sent ({code}): {message}");
                    Finish();
                    errorLabel.ShowMessage(code == 429 ? RateLimitedMessage : FailedMessage);
                });
        }

        private void Finish()
        {
            sending = false;
            sendButton.interactable = true;
            busy.Hide();
        }

        private void RenderRating()
        {
            ratingLabel.text = starRating.Value > 0 ? FeedbackForm.RatingLabel(starRating.Value) : "Chạm vào sao để đánh giá";
            if (starRating.Value > 0)
            {
                errorLabel.ShowMessage(null);
            }
        }

        private void RenderCounter()
        {
            counterLabel.text = $"{contentInput.text.Length}/{FeedbackForm.MaxContentLength}";
        }
    }
}
