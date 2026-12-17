using System;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Handles Land Purchase Confirmation (balance validation, remaining balance, duplicate-tap guard)
    /// and Digital Ownership Certificate display + QR matrix + PDF export.
    /// Never modifies wallet balances directly; delegates strictly to LandManager.
    /// </summary>
    public sealed class LandSystemModals : MonoBehaviour
    {
        private LandManager _land;
        private PlayerEconomyManager _economy;
        private Action<string> _onStatusBanner;
        private Action<OwnershipCertificate> _onPurchaseSuccess;
        private Action _onViewOwnedLand;

        // Purchase confirmation modal widgets
        private GameObject _confirmRoot;
        private Text _confirmTitle;
        private Text _confirmBody;
        private Text _confirmBalanceText;
        private Button _confirmBuyBtn;
        private Text _confirmBuyBtnLabel;

        private LandPlot _pendingPlot;
        private string _pendingOwnerId;
        private string _pendingOwnerName;
        private string _pendingIdempotencyKey;
        private bool _purchaseSubmitting;

        // Ownership certificate modal widgets
        private GameObject _certRoot;
        private Text _certHeaderText;
        private Text _certBodyText;
        private Text _certDisclaimerText;
        private RawImage _certQrImage;
        private Text _certPdfFeedbackText;
        private Texture2D _qrTex;
        private OwnershipCertificate _activeCert;

        public bool IsConfirmOpen => _confirmRoot != null && _confirmRoot.activeSelf;
        public bool IsCertificateOpen => _certRoot != null && _certRoot.activeSelf;

        public void Initialize(
            Transform canvasTransform,
            LandManager land,
            PlayerEconomyManager economy,
            Action<string> onStatusBanner,
            Action<OwnershipCertificate> onPurchaseSuccess,
            Action onViewOwnedLand)
        {
            _land = land;
            _economy = economy;
            _onStatusBanner = onStatusBanner;
            _onPurchaseSuccess = onPurchaseSuccess;
            _onViewOwnedLand = onViewOwnedLand;

            BuildConfirmModal(canvasTransform);
            BuildCertificateModal(canvasTransform);
        }

        public void OpenPurchaseConfirm(LandPlot plot, string ownerId, string ownerName)
        {
            if (plot == null || _confirmRoot == null) return;
            _pendingPlot = plot;
            _pendingOwnerId = ownerId;
            _pendingOwnerName = ownerName;
            _pendingIdempotencyKey = $"UI-BUY-{plot.PlotId}-{Guid.NewGuid():N}";
            _purchaseSubmitting = false;

            double balance = _economy != null ? _economy.CashBalance : 0.0;
            double price = plot.MarketPrice;
            double remaining = balance - price;
            bool canAfford = _economy != null && _economy.CanAfford(price);
            bool available = plot.OwnershipStatus == PlotOwnershipStatus.Available && string.IsNullOrEmpty(plot.OwnerId);

            _confirmTitle.text = $"CONFIRM LAND PURCHASE — {plot.PlotId}";
            _confirmBody.text =
                $"<b>Plot:</b> {plot.DisplayName} ({plot.PlotId})\n" +
                $"<b>District:</b> {plot.DistrictName}\n" +
                $"<b>Land Area:</b> {plot.AreaSqm:N0} m² ({plot.LengthMeters:F0}m x {plot.WidthMeters:F0}m)\n" +
                $"<b>Zoning:</b> {plot.Zone}  |  <b>Max Floors:</b> {plot.MaxAllowedFloors}\n" +
                $"<b>Road Access:</b> {plot.RoadAccess}\n" +
                $"<b>Total Purchase Price:</b> <color=#FFD166>${price:N0}</color>";

            string remHex = remaining >= 0 ? "#6CE59A" : "#FF6B6B";
            _confirmBalanceText.text =
                $"<b>Current Wallet Balance:</b> ${balance:N0}\n" +
                $"<b>Remaining After Purchase:</b> <color={remHex}>${remaining:N0}</color>" +
                (!available ? $"\n<color=#FF6B6B>Plot status is {plot.OwnershipStatus} and cannot be purchased.</color>"
                    : (!canAfford ? "\n<color=#FF6B6B>Insufficient funds in wallet!</color>" : string.Empty));

            bool enabled = available && canAfford;
            _confirmBuyBtn.interactable = enabled;
            _confirmBuyBtn.GetComponent<Image>().color = enabled
                ? new Color(0.14f, 0.58f, 0.30f)
                : new Color(0.32f, 0.34f, 0.38f);
            _confirmBuyBtnLabel.text = enabled ? $"CONFIRM BUY (${price:N0})" : "PURCHASE BLOCKED";

            _confirmRoot.SetActive(true);
            _confirmRoot.transform.SetAsLastSibling();
        }

        public void OpenCertificate(OwnershipCertificate cert)
        {
            if (cert == null || _certRoot == null) return;
            _activeCert = cert;

            _certHeaderText.text = $"CIVIL EMPIRE — DIGITAL OWNERSHIP CERTIFICATE\n<size=16>{cert.certificateNumber}  |  Deed: {cert.deedId}</size>";
            _certBodyText.text =
                $"<b>Owner Player:</b> {cert.ownerName} ({cert.ownerId})\n" +
                $"<b>Plot ID & Name:</b> {cert.plotId} — {cert.plotName}\n" +
                $"<b>District:</b> {cert.districtName}\n" +
                $"<b>Land Area:</b> {cert.landAreaSqm:N0} sq.m ({cert.dimensionsText})\n" +
                $"<b>Zoning Category:</b> {cert.zone}\n" +
                $"<b>Purchase Price:</b> <color=#6CE59A>${cert.purchasePrice:N0}</color>\n" +
                $"<b>Purchase Date (UTC):</b> {cert.issuedUtc}\n" +
                $"<b>Transaction ID:</b> {cert.transactionId}\n" +
                $"<b>Verification Status:</b> <color=#6CE59A>{cert.verificationStatus}</color>\n" +
                $"<b>Verification Code:</b> <color=#FFD166>{cert.verificationCode}</color>";

            _certDisclaimerText.text = string.IsNullOrEmpty(cert.disclaimer)
                ? OwnershipCertificate.DefaultDisclaimer
                : cert.disclaimer;

            _certPdfFeedbackText.text = string.IsNullOrEmpty(cert.exportedPdfPath)
                ? "Tap 'EXPORT PDF' to save an offline digital copy."
                : $"PDF saved at: {cert.exportedPdfPath}";

            if (_qrTex != null) Destroy(_qrTex);
            _qrTex = CertificatePdfExporter.GenerateVerificationQrTexture(cert.verificationCode, 7);
            _certQrImage.texture = _qrTex;

            _certRoot.SetActive(true);
            _certRoot.transform.SetAsLastSibling();
        }

        public void CloseAll()
        {
            if (_confirmRoot != null) _confirmRoot.SetActive(false);
            if (_certRoot != null) _certRoot.SetActive(false);
        }

        private void OnConfirmClicked()
        {
            if (_purchaseSubmitting || _pendingPlot == null || _land == null) return;
            _purchaseSubmitting = true;
            _confirmBuyBtn.interactable = false;

            var res = _land.TryPurchasePlot(_pendingPlot, _pendingOwnerId, _pendingOwnerName, _pendingIdempotencyKey);
            _onStatusBanner?.Invoke(res.Message);

            if (res.Success)
            {
                _confirmRoot.SetActive(false);
                _onPurchaseSuccess?.Invoke(res.Certificate);
                OpenCertificate(res.Certificate);
            }
            else
            {
                _confirmBalanceText.text += $"\n<color=#FF6B6B>{res.Message}</color>";
            }

            _purchaseSubmitting = false;
        }

        private void OnExportPdfClicked()
        {
            if (_activeCert == null) return;
            if (CertificatePdfExporter.ExportCertificatePdf(_activeCert, out string path))
            {
                _certPdfFeedbackText.text = $"Exported PDF: {path}";
                _onStatusBanner?.Invoke($"Certificate PDF exported to {path}");
            }
            else
            {
                _certPdfFeedbackText.text = "Failed to export PDF file.";
            }
        }

        private void BuildConfirmModal(Transform canvas)
        {
            var backdrop = UIBuilderHelper.CreatePanel("PurchaseConfirmModal", canvas, new Color(0.02f, 0.04f, 0.07f, 0.78f),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _confirmRoot = backdrop.gameObject;

            var card = UIBuilderHelper.CreatePanel("Card", backdrop, new Color(0.08f, 0.12f, 0.18f, 0.98f),
                new Vector2(0.22f, 0.18f), new Vector2(0.78f, 0.84f), Vector2.zero, Vector2.zero);

            var hdr = UIBuilderHelper.CreatePanel("Header", card, new Color(0.14f, 0.28f, 0.42f, 1f),
                new Vector2(0f, 0.84f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            _confirmTitle = UIBuilderHelper.CreateText("Title", hdr, "CONFIRM LAND PURCHASE", 22, new Color(0.98f, 0.84f, 0.30f), TextAnchor.MiddleLeft);

            var bodyRt = UIBuilderHelper.CreatePanel("Body", card, new Color(0.10f, 0.15f, 0.22f, 0.9f),
                new Vector2(0.04f, 0.42f), new Vector2(0.96f, 0.81f), Vector2.zero, Vector2.zero);
            _confirmBody = UIBuilderHelper.CreateText("BodyText", bodyRt, "", 18, Color.white, TextAnchor.UpperLeft);

            var balRt = UIBuilderHelper.CreatePanel("BalanceBox", card, new Color(0.06f, 0.10f, 0.15f, 0.95f),
                new Vector2(0.04f, 0.20f), new Vector2(0.96f, 0.40f), Vector2.zero, Vector2.zero);
            _confirmBalanceText = UIBuilderHelper.CreateText("BalanceText", balRt, "", 18, Color.white, TextAnchor.MiddleLeft);

            var cancelBtn = UIBuilderHelper.CreateButton("CancelBtn", card, "CANCEL", new Color(0.55f, 0.22f, 0.22f),
                () => _confirmRoot.SetActive(false), 18);
            var cancelRt = cancelBtn.GetComponent<RectTransform>();
            cancelRt.anchorMin = new Vector2(0.04f, 0.04f);
            cancelRt.anchorMax = new Vector2(0.42f, 0.16f);
            cancelRt.offsetMin = Vector2.zero;
            cancelRt.offsetMax = Vector2.zero;

            _confirmBuyBtn = UIBuilderHelper.CreateButton("ConfirmBuyBtn", card, "CONFIRM PURCHASE", new Color(0.14f, 0.58f, 0.30f),
                OnConfirmClicked, 18);
            _confirmBuyBtnLabel = _confirmBuyBtn.GetComponentInChildren<Text>();
            var buyRt = _confirmBuyBtn.GetComponent<RectTransform>();
            buyRt.anchorMin = new Vector2(0.46f, 0.04f);
            buyRt.anchorMax = new Vector2(0.96f, 0.16f);
            buyRt.offsetMin = Vector2.zero;
            buyRt.offsetMax = Vector2.zero;

            _confirmRoot.SetActive(false);
        }

        private void BuildCertificateModal(Transform canvas)
        {
            var backdrop = UIBuilderHelper.CreatePanel("OwnershipCertificateModal", canvas, new Color(0.02f, 0.04f, 0.07f, 0.82f),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _certRoot = backdrop.gameObject;

            var card = UIBuilderHelper.CreatePanel("CertCard", backdrop, new Color(0.08f, 0.11f, 0.17f, 0.99f),
                new Vector2(0.14f, 0.10f), new Vector2(0.86f, 0.90f), Vector2.zero, Vector2.zero);

            var banner = UIBuilderHelper.CreatePanel("Banner", card, new Color(0.14f, 0.34f, 0.24f, 1f),
                new Vector2(0f, 0.82f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            _certHeaderText = UIBuilderHelper.CreateText("CertHdr", banner, "CIVIL EMPIRE CERTIFICATE", 22, new Color(0.98f, 0.88f, 0.36f), TextAnchor.MiddleLeft);

            var detailsRt = UIBuilderHelper.CreatePanel("Details", card, new Color(0.11f, 0.15f, 0.21f, 0.95f),
                new Vector2(0.03f, 0.27f), new Vector2(0.68f, 0.79f), Vector2.zero, Vector2.zero);
            _certBodyText = UIBuilderHelper.CreateText("CertBody", detailsRt, "", 17, Color.white, TextAnchor.UpperLeft);

            var qrPanel = UIBuilderHelper.CreatePanel("QrPanel", card, new Color(0.95f, 0.96f, 0.98f, 1f),
                new Vector2(0.71f, 0.42f), new Vector2(0.97f, 0.79f), Vector2.zero, Vector2.zero);
            var qrGo = new GameObject("QrCodeImage", typeof(RectTransform), typeof(RawImage));
            var qrRt = qrGo.GetComponent<RectTransform>();
            qrRt.SetParent(qrPanel, false);
            qrRt.anchorMin = new Vector2(0.08f, 0.08f);
            qrRt.anchorMax = new Vector2(0.92f, 0.92f);
            qrRt.offsetMin = Vector2.zero;
            qrRt.offsetMax = Vector2.zero;
            _certQrImage = qrGo.GetComponent<RawImage>();

            var qrCaptionPanel = UIBuilderHelper.CreatePanel("QrCaption", card, new Color(0, 0, 0, 0),
                new Vector2(0.70f, 0.28f), new Vector2(0.98f, 0.41f), Vector2.zero, Vector2.zero);
            _certPdfFeedbackText = UIBuilderHelper.CreateText("PdfStatus", qrCaptionPanel, "", 13, new Color(0.75f, 0.88f, 0.98f), TextAnchor.UpperCenter);

            var discPanel = UIBuilderHelper.CreatePanel("Disclaimer", card, new Color(0.18f, 0.14f, 0.08f, 0.9f),
                new Vector2(0.03f, 0.16f), new Vector2(0.97f, 0.25f), Vector2.zero, Vector2.zero);
            _certDisclaimerText = UIBuilderHelper.CreateText("DiscText", discPanel, "", 14, new Color(0.98f, 0.82f, 0.40f), TextAnchor.MiddleCenter);

            var pdfBtn = UIBuilderHelper.CreateButton("ExportPdfBtn", card, "EXPORT PDF", new Color(0.16f, 0.46f, 0.70f),
                OnExportPdfClicked, 17);
            var pdfRt = pdfBtn.GetComponent<RectTransform>();
            pdfRt.anchorMin = new Vector2(0.03f, 0.03f);
            pdfRt.anchorMax = new Vector2(0.32f, 0.14f);
            pdfRt.offsetMin = Vector2.zero;
            pdfRt.offsetMax = Vector2.zero;

            var ownedBtn = UIBuilderHelper.CreateButton("ViewOwnedBtn", card, "VIEW OWNED LAND", new Color(0.16f, 0.54f, 0.34f), () =>
            {
                _certRoot.SetActive(false);
                _onViewOwnedLand?.Invoke();
            }, 17);
            var ownedRt = ownedBtn.GetComponent<RectTransform>();
            ownedRt.anchorMin = new Vector2(0.35f, 0.03f);
            ownedRt.anchorMax = new Vector2(0.68f, 0.14f);
            ownedRt.offsetMin = Vector2.zero;
            ownedRt.offsetMax = Vector2.zero;

            var closeBtn = UIBuilderHelper.CreateButton("CloseCertBtn", card, "CLOSE", new Color(0.56f, 0.20f, 0.20f),
                () => _certRoot.SetActive(false), 17);
            var closeRt = closeBtn.GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(0.71f, 0.03f);
            closeRt.anchorMax = new Vector2(0.97f, 0.14f);
            closeRt.offsetMin = Vector2.zero;
            closeRt.offsetMax = Vector2.zero;

            _certRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_qrTex != null) Destroy(_qrTex);
        }
    }
}
