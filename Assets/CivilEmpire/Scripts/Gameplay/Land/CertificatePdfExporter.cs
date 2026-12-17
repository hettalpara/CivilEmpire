using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace CivilEmpire.Land
{
    /// <summary>
    /// Generates an authentic multi-object PDF 1.4 file and deterministic QR verification matrix
    /// for in-game fictional Digital Ownership Certificates.
    /// </summary>
    public static class CertificatePdfExporter
    {
        public static string GetDefaultExportDirectory()
        {
            string dir = Path.Combine(Application.persistentDataPath, "Certificates");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        public static bool ExportCertificatePdf(OwnershipCertificate cert, out string pdfPath, string customDirectory = null)
        {
            pdfPath = string.Empty;
            if (cert == null || string.IsNullOrWhiteSpace(cert.certificateNumber)) return false;

            try
            {
                string dir = string.IsNullOrWhiteSpace(customDirectory) ? GetDefaultExportDirectory() : customDirectory;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                string safeName = string.Join("_", cert.certificateNumber.Split(Path.GetInvalidFileNameChars()));
                pdfPath = Path.Combine(dir, $"{safeName}.pdf");

                string[] lines =
                {
                    "CIVIL EMPIRE - DIGITAL LAND OWNERSHIP CERTIFICATE",
                    "================================================================",
                    $"Certificate Number : {cert.certificateNumber}",
                    $"Deed Reference     : {cert.deedId}",
                    $"Owner Player Name  : {cert.ownerName} ({cert.ownerId})",
                    $"Plot ID & Name     : {cert.plotId} - {cert.plotName}",
                    $"District           : {cert.districtName}",
                    $"Land Area          : {cert.landAreaSqm:N0} sq.m ({cert.dimensionsText})",
                    $"Zoning Category    : {cert.zone}",
                    $"Purchase Price     : ${cert.purchasePrice:N2}",
                    $"Purchase Date (UTC): {cert.issuedUtc}",
                    $"Transaction ID     : {cert.transactionId}",
                    $"Verification Status: {cert.verificationStatus}",
                    $"Verification Code  : {cert.verificationCode}",
                    "----------------------------------------------------------------",
                    "DISCLAIMER: Fictional in-game ownership certificate only.",
                    "This document is not a real-world legal land title."
                };

                byte[] pdfBytes = BuildPdfBytes(lines);
                File.WriteAllBytes(pdfPath, pdfBytes);
                cert.exportedPdfPath = pdfPath;
                return File.Exists(pdfPath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CertificatePdfExporter] Export failed: {ex.Message}");
                return false;
            }
        }

        private static byte[] BuildPdfBytes(string[] lines)
        {
            var content = new StringBuilder();
            content.Append("BT\n/F1 12 Tf\n54 742 Td\n");
            for (int i = 0; i < lines.Length; i++)
            {
                string escaped = EscapePdfText(lines[i]);
                content.Append($"({escaped}) Tj\n");
                if (i < lines.Length - 1) content.Append("0 -20 Td\n");
            }
            content.Append("ET\n");
            string streamBody = content.ToString();

            var objects = new List<string>
            {
                "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
                "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
                "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n",
                $"4 0 obj\n<< /Length {Encoding.ASCII.GetByteCount(streamBody)} >>\nstream\n{streamBody}endstream\nendobj\n",
                "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>\nendobj\n"
            };

            var sb = new StringBuilder();
            sb.Append("%PDF-1.4\n");
            var offsets = new List<int> { 0 };
            for (int i = 0; i < objects.Count; i++)
            {
                offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
                sb.Append(objects[i]);
            }

            int xrefOffset = Encoding.ASCII.GetByteCount(sb.ToString());
            sb.Append($"xref\n0 {offsets.Count}\n");
            sb.Append("0000000000 65535 f \n");
            for (int i = 1; i < offsets.Count; i++)
            {
                sb.Append($"{offsets[i]:D10} 00000 n \n");
            }
            sb.Append($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        private static string EscapePdfText(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            var sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (c < 32 || c > 126) c = ' ';
                if (c == '\\' || c == '(' || c == ')') sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        public static Texture2D GenerateVerificationQrTexture(string verificationCode, int pixelsPerModule = 6)
        {
            const int size = 21;
            int pxSize = size * pixelsPerModule;
            var tex = new Texture2D(pxSize, pxSize, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            byte[] hash;
            using (var sha = SHA256.Create())
            {
                hash = sha.ComputeHash(Encoding.UTF8.GetBytes(verificationCode ?? "CIVIL-EMPIRE"));
            }

            bool[,] modules = new bool[size, size];
            StampFinderPattern(modules, 0, 0);
            StampFinderPattern(modules, size - 7, 0);
            StampFinderPattern(modules, 0, size - 7);

            int bitIdx = 0;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (IsInFinderZone(x, y, size)) continue;
                    int b = hash[(bitIdx / 8) % hash.Length];
                    modules[x, y] = ((b >> (bitIdx % 8)) & 1) == 1;
                    bitIdx++;
                }
            }

            Color dark = new(0.06f, 0.10f, 0.16f, 1f);
            Color light = new(0.97f, 0.98f, 0.99f, 1f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Color col = modules[x, y] ? dark : light;
                    for (int dy = 0; dy < pixelsPerModule; dy++)
                    {
                        for (int dx = 0; dx < pixelsPerModule; dx++)
                        {
                            tex.SetPixel(x * pixelsPerModule + dx, (size - 1 - y) * pixelsPerModule + dy, col);
                        }
                    }
                }
            }
            tex.Apply();
            return tex;
        }

        private static bool IsInFinderZone(int x, int y, int size)
        {
            return (x < 8 && y < 8) || (x >= size - 8 && y < 8) || (x < 8 && y >= size - 8);
        }

        private static void StampFinderPattern(bool[,] grid, int ox, int oy)
        {
            for (int y = 0; y < 7; y++)
            {
                for (int x = 0; x < 7; x++)
                {
                    bool outer = x == 0 || x == 6 || y == 0 || y == 6;
                    bool inner = x >= 2 && x <= 4 && y >= 2 && y <= 4;
                    grid[ox + x, oy + y] = outer || inner;
                }
            }
        }
    }
}
