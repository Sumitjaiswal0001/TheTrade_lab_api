using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Web;

namespace ProjectAPI.Models
{
    public class Utils
    {
        public static string SaveFile(string base64string, string folder, string extension)
        {
            if (string.IsNullOrWhiteSpace(base64string))
                return string.Empty;

            var path = HttpContext.Current.Server.MapPath($"~/Content/{folder}/");
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);

            string cleanBase64 = base64string.Trim();
            string resolvedExtension = string.IsNullOrWhiteSpace(extension) ? ".png" : extension;

            // Strip data URI prefix (e.g., "data:image/png;base64,")
            int base64MarkerIndex = cleanBase64.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
            if (base64MarkerIndex >= 0)
            {
                string header = cleanBase64.Substring(0, base64MarkerIndex).ToLowerInvariant();
                if (header.Contains("image/jpeg") || header.Contains("image/jpg"))
                    resolvedExtension = ".jpg";
                else if (header.Contains("image/webp"))
                    resolvedExtension = ".webp";
                else if (header.Contains("image/gif"))
                    resolvedExtension = ".gif";
                else if (header.Contains("image/png"))
                    resolvedExtension = ".png";

                cleanBase64 = cleanBase64.Substring(base64MarkerIndex + 7);
            }

            cleanBase64 = cleanBase64.Replace("\r", string.Empty).Replace("\n", string.Empty).Replace(" ", "+");
            int mod4 = cleanBase64.Length % 4;
            if (mod4 > 0)
                cleanBase64 += new string('=', 4 - mod4);

            byte[] imageBytes = Convert.FromBase64String(cleanBase64);
            string pic = Guid.NewGuid() + resolvedExtension;
            string fullPath = Path.Combine(path, pic);

            if (resolvedExtension.Equals(".webp", StringComparison.OrdinalIgnoreCase))
            {
                File.WriteAllBytes(fullPath, imageBytes);
                return $"/Content/{folder}/{pic}";
            }

            using (var ms = new MemoryStream(imageBytes))
            using (var image = System.Drawing.Image.FromStream(ms, true))
            {
                ImageFormat format = ImageFormat.Png;
                if (resolvedExtension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    resolvedExtension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
                {
                    format = ImageFormat.Jpeg;
                }
                else if (resolvedExtension.Equals(".gif", StringComparison.OrdinalIgnoreCase))
                {
                    format = ImageFormat.Gif;
                }

                image.Save(fullPath, format);
            }

            return $"/Content/{folder}/{pic}";
        }

        public class BarCodeGenerator
        {
            public static byte[] GetBarCode(String value)
            {
                Zen.Barcode.Code128BarcodeDraw barCode = Zen.Barcode.BarcodeDrawFactory.Code128WithChecksum;
                Image img = barCode.Draw(value, 50);
                byte[] data = null;
                using (MemoryStream ms = new MemoryStream())
                {
                    img.Save(ms, ImageFormat.Png);
                    data = ms.ToArray();
                }
                return data;
            }
        }
    }
}