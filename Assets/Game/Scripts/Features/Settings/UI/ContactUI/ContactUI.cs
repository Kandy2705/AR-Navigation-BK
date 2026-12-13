using Game.Foundation.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Settings
{
    /// <summary>
    /// "Thông tin liên hệ": address, phone and email. Tapping the address opens a map app, the phone row the dialer,
    /// the email row and "Gửi Email" the mail app (Gmail when it is the phone's mail app).
    /// </summary>
    public class ContactUI : UiPage
    {
        [SerializeField] private Button backButton;
        [SerializeField] private TMP_Text addressLabel;
        [SerializeField] private TMP_Text phoneLabel;
        [SerializeField] private TMP_Text emailLabel;
        [SerializeField] private Button sendEmailButton;
        [SerializeField] private Button addressButton;
        [SerializeField] private Button phoneButton;
        [SerializeField] private Button emailButton;

        private void Awake()
        {
            backButton.onClick.AddListener(GoBack);
            sendEmailButton.onClick.AddListener(() => ContactInfo.OpenUrl(ContactInfo.MailUrl));
            if (addressButton != null)
            {
                addressButton.onClick.AddListener(() => ContactInfo.OpenUrl(ContactInfo.MapsUrl));
            }

            if (phoneButton != null)
            {
                phoneButton.onClick.AddListener(() => ContactInfo.OpenUrl(ContactInfo.PhoneUrl));
            }

            if (emailButton != null)
            {
                emailButton.onClick.AddListener(() => ContactInfo.OpenUrl(ContactInfo.MailUrl));
            }
        }

        protected override void OnShow()
        {
            addressLabel.text = ContactInfo.Address;
            phoneLabel.text = ContactInfo.Phone;
            emailLabel.text = ContactInfo.Email;
        }
    }
}
