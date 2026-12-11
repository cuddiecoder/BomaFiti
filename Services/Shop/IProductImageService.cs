using Microsoft.Extensions.Options;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BomaFiti.Services.Shop
{
    public class SharedUploadSettings
    {
        public string PhysicalPath { get; set; } = string.Empty;
        public string RequestPath { get; set; } = "/uploads";
    }

    public record ImageSaveResult(bool Success, string? Path, string? Error);

    public interface IProductImageService
    {
        Task<ImageSaveResult> SaveAsync(IFormFile file, CancellationToken cancellationToken = default);
        void Delete(string relativePath);
    }

    /// <summary>
    /// Saves product images to the shared upload folder.
    ///
    /// WHY A SHARED FOLDER: BomaFiti and other apps serve static
    /// files from their own wwwroot, so an image written into this
    /// application's folder would be invisible to the storefront. Both point
    /// at one physical directory instead, configured identically.
    ///
    /// SECURITY - file upload is the most abused feature in most web
    /// applications, so the checks here are deliberate rather than incidental:
    ///
    ///   1. The extension is checked against a whitelist, not a blacklist. A
    ///      blacklist is a losing game - there is always another executable
    ///      extension somebody has not thought of.
    ///
    ///   2. The file's actual CONTENT is checked, not just its name. Renaming
    ///      shell.aspx to shell.jpg defeats an extension check on its own, so
    ///      the leading bytes are inspected for a real image signature.
    ///
    ///   3. The stored filename is GENERATED, never taken from the upload.
    ///      A user-supplied name is the route to path traversal - a file
    ///      called "../../appsettings.json" would otherwise be written exactly
    ///      where its name says.
    ///
    ///   4. Size is capped, so one upload cannot fill the disk.
    /// </summary>
    public class ProductImageService : IProductImageService
    {
        private readonly SharedUploadSettings _settings;
        private readonly ILogger<ProductImageService> _logger;

        private const long MaxBytes = 5 * 1024 * 1024; // 5 MB
        private const string SubFolder = "products";

        private static readonly string[] AllowedExtensions =
            { ".jpg", ".jpeg", ".png", ".webp", ".gif" };

        public ProductImageService(
            IOptions<SharedUploadSettings> settings,
            ILogger<ProductImageService> logger)
        {
            _settings = settings.Value;
            _logger = logger;
        }

        public async Task<ImageSaveResult> SaveAsync(
            IFormFile file, CancellationToken cancellationToken = default)
        {
            if (file == null || file.Length == 0)
            {
                return new ImageSaveResult(false, null, "No file was supplied.");
            }

            if (file.Length > MaxBytes)
            {
                return new ImageSaveResult(false, null,
                    $"That file is {file.Length / 1024 / 1024:N1} MB. The limit is 5 MB.");
            }

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();

            if (!AllowedExtensions.Contains(extension))
            {
                return new ImageSaveResult(false, null,
                    $"'{extension}' is not an accepted image type. Use JPG, PNG, WebP or GIF.");
            }

            // Content check. An extension proves nothing on its own - anyone
            // can rename a file - so the first bytes are read and matched
            // against known image signatures.
            if (!await LooksLikeAnImageAsync(file, extension, cancellationToken))
            {
                _logger.LogWarning(
                    "Upload rejected: {FileName} has an image extension but does not contain image data.",
                    file.FileName);

                return new ImageSaveResult(false, null,
                    "That file does not appear to be a real image.");
            }

            if (string.IsNullOrWhiteSpace(_settings.PhysicalPath))
            {
                return new ImageSaveResult(false, null,
                    "The shared upload folder is not configured. Contact your administrator.");
            }

            var folder = Path.Combine(_settings.PhysicalPath, SubFolder);
            Directory.CreateDirectory(folder);

            // The filename is generated, never derived from the upload. This
            // is what closes off path traversal entirely - there is no user
            // input anywhere in the resulting path.
            var storedName = $"{Guid.NewGuid():N}{extension}";
            var fullPath = Path.Combine(folder, storedName);

            try
            {
                await using var stream = new FileStream(fullPath, FileMode.Create);
                await file.CopyToAsync(stream, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to write uploaded image to {Path}", fullPath);
                return new ImageSaveResult(false, null, "The image could not be saved.");
            }

            // Forward slashes regardless of platform - this becomes a URL,
            // not a filesystem path, and Windows backslashes would break it.
            var relativePath = $"{_settings.RequestPath.TrimEnd('/')}/{SubFolder}/{storedName}";

            return new ImageSaveResult(true, relativePath, null);
        }

        public void Delete(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return;
            if (string.IsNullOrWhiteSpace(_settings.PhysicalPath)) return;

            try
            {
                var fileName = Path.GetFileName(relativePath);

                // Only the filename is used, discarding any directory portion
                // of the stored value. Even if a malformed path somehow
                // reached the database, this cannot delete outside the
                // products folder.
                if (string.IsNullOrWhiteSpace(fileName)) return;

                var fullPath = Path.Combine(_settings.PhysicalPath, SubFolder, fileName);

                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
            }
            catch (Exception ex)
            {
                // A failed delete leaves an orphaned file, which wastes disk
                // but breaks nothing. Not worth failing the user's action over.
                _logger.LogWarning(ex, "Could not delete image file {Path}", relativePath);
            }
        }

        /// <summary>
        /// Checks the leading bytes against known image signatures.
        ///
        /// Not a complete validation - a file can begin with valid JPEG bytes
        /// and still contain something else afterwards. What it does stop is
        /// the common case of an executable or script simply renamed to .jpg,
        /// which an extension check alone would wave straight through.
        /// </summary>
        private static async Task<bool> LooksLikeAnImageAsync(
            IFormFile file, string extension, CancellationToken cancellationToken)
        {
            try
            {
                await using var stream = file.OpenReadStream();
                var header = new byte[12];
                var read = await stream.ReadAsync(header.AsMemory(0, 12), cancellationToken);

                if (read < 4) return false;

                var isJpeg = header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
                var isPng = header[0] == 0x89 && header[1] == 0x50 &&
                    header[2] == 0x4E && header[3] == 0x47;
                var isGif = header[0] == 0x47 && header[1] == 0x49 &&
                    header[2] == 0x46 && header[3] == 0x38;
                var isWebp = read >= 12 &&
                    header[0] == 0x52 && header[1] == 0x49 &&
                    header[2] == 0x46 && header[3] == 0x46 &&
                    header[8] == 0x57 && header[9] == 0x45 &&
                    header[10] == 0x42 && header[11] == 0x50;

                return extension switch
                {
                    ".jpg" or ".jpeg" => isJpeg,
                    ".png" => isPng,
                    ".gif" => isGif,
                    ".webp" => isWebp,
                    _ => false
                };
            }
            catch
            {
                return false;
            }
        }
    }
}
