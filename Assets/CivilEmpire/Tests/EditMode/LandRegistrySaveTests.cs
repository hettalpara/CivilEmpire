using System;
using System.IO;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class LandRegistrySaveTests
    {
        private const string TestSlot = "unit_test_land_registry";

        [SetUp]
        public void SetUp() => new LandRegistrySaveService().Delete(TestSlot);

        [TearDown]
        public void TearDown() => new LandRegistrySaveService().Delete(TestSlot);

        [Test]
        public void SaveAndLoad_RoundTripsPlotsTransactionsAndCertificates()
        {
            var svc = new LandRegistrySaveService();
            var data = new LandRegistrySaveData
            {
                playerId = "local-player",
                localPrototypeCash = 108000.0,
                localPrototypeXp = 160
            };
            data.plots.Add(new LandPlotSaveRecord
            {
                plotId = "PLOT-RES-01",
                ownershipStatus = PlotOwnershipStatus.Owned,
                ownerId = "local-player",
                ownerName = "Alex Mercer"
            });
            data.transactions.Add(new WalletTransactionRecord
            {
                transactionId = "TX-TEST-01",
                type = "DEBIT",
                amount = 42000.0,
                balanceBefore = 150000.0,
                balanceAfter = 108000.0,
                reason = "Land Purchase: PLOT-RES-01",
                plotId = "PLOT-RES-01"
            });
            data.certificates.Add(new OwnershipCertificate
            {
                certificateNumber = "CERT-CE-2026-100001",
                deedId = "CE-DEED-2026-1001",
                ownerId = "local-player",
                ownerName = "Alex Mercer",
                plotId = "PLOT-RES-01",
                plotName = "Oakwood Lot 01",
                districtName = "Oakwood Residential District",
                landAreaSqm = 484.0,
                dimensionsText = "22m x 22m",
                zone = ZoneType.Residential,
                purchasePrice = 42000.0,
                transactionId = "TX-TEST-01",
                verificationStatus = "VERIFIED (IN-GAME)",
                verificationCode = "CE-1122-3344-5566",
                disclaimer = OwnershipCertificate.DefaultDisclaimer
            });

            Assert.IsTrue(svc.Save(data, TestSlot));
            Assert.IsTrue(svc.TryLoad(out var loaded, TestSlot));
            Assert.AreEqual(LandRegistrySaveData.CurrentSchemaVersion, loaded.saveVersion);
            Assert.AreEqual(108000.0, loaded.localPrototypeCash, 0.01);
            Assert.AreEqual(1, loaded.plots.Count);
            Assert.AreEqual(PlotOwnershipStatus.Owned, loaded.plots[0].ownershipStatus);
            Assert.AreEqual(1, loaded.transactions.Count);
            Assert.AreEqual(1, loaded.certificates.Count);
            Assert.AreEqual("CERT-CE-2026-100001", loaded.certificates[0].certificateNumber);
        }

        [Test]
        public void CertificatePdfExporter_WritesValidPdfFileAndQrTexture()
        {
            var cert = new OwnershipCertificate
            {
                certificateNumber = "CERT-CE-UNIT-999999",
                deedId = "CE-DEED-UNIT-99",
                ownerId = "local-player",
                ownerName = "Alex Mercer",
                plotId = "PLOT-AGR-01",
                plotName = "Greenbelt Farm Lot 01",
                districtName = "Greenbelt Agricultural Belt",
                landAreaSqm = 624.0,
                dimensionsText = "26m x 24m",
                zone = ZoneType.Agricultural,
                purchasePrice = 32000.0,
                issuedUtc = DateTime.UtcNow.ToString("O"),
                transactionId = "TX-UNIT-99",
                verificationStatus = "VERIFIED (IN-GAME)",
                verificationCode = "CE-AABB-CCDD-EEFF",
                disclaimer = OwnershipCertificate.DefaultDisclaimer
            };

            string tempDir = Path.Combine(Application.temporaryCachePath, "UnitCertPdfTests");
            Assert.IsTrue(CertificatePdfExporter.ExportCertificatePdf(cert, out string pdfPath, tempDir));
            Assert.IsTrue(File.Exists(pdfPath));
            string rawHeader = File.ReadAllText(pdfPath);
            Assert.IsTrue(rawHeader.StartsWith("%PDF-1.4"), "Exported file must have valid PDF 1.4 header");
            Assert.IsTrue(rawHeader.Contains("CERT-CE-UNIT-999999"));
            Assert.IsTrue(rawHeader.Contains("Fictional in-game ownership certificate"));

            var qrTex = CertificatePdfExporter.GenerateVerificationQrTexture(cert.verificationCode, 6);
            Assert.IsNotNull(qrTex);
            Assert.AreEqual(21 * 6, qrTex.width);
            UnityEngine.Object.DestroyImmediate(qrTex);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }
}
