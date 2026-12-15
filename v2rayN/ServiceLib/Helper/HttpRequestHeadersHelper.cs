using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ServiceLib.Helper;

public static class HttpRequestHeadersHelper
{
    private static readonly Lazy<string> _cachedHwid = new(ComputeDeviceHwid);

    public static Dictionary<string, string> GetDeviceHwidHeaders()
    {
        var osName = OperatingSystem.IsWindows()
            ? "Windows"
            : OperatingSystem.IsMacOS()
                ? "macOS"
                : "Linux";

        var rawModel = Environment.MachineName;
        var deviceModel = !string.IsNullOrWhiteSpace(rawModel) && rawModel.All(c => c is >= ' ' and <= '~')
            ? rawModel.Trim()
            : "PC";

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-HWID"] = _cachedHwid.Value,
            ["X-Device-OS"] = osName,
            ["X-Ver-OS"] = Environment.OSVersion.Version.ToString(),
            ["X-Device-Model"] = deviceModel,
        };
    }

    public static Dictionary<string, string> MergeWithHwidHeaders(IReadOnlyDictionary<string, string>? userHeaders)
    {
        var merged = GetDeviceHwidHeaders();
        if (userHeaders is { Count: > 0 })
        {
            foreach (var kv in userHeaders)
            {
                merged[kv.Key] = kv.Value;
            }
        }
        return merged;
    }

    private static string ComputeDeviceHwid()
    {
        string? rawId = null;

        if (OperatingSystem.IsWindows())
        {
            rawId = TryReadWindowsMachineGuid();
        }
        else if (OperatingSystem.IsLinux())
        {
            rawId = TryReadFirstExistingFile("/etc/machine-id", "/var/lib/dbus/machine-id");
        }

        if (string.IsNullOrWhiteSpace(rawId))
        {
            rawId = $"{Environment.MachineName}|{Environment.UserName}";
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawId.Trim()));
        return Convert.ToHexStringLower(hash)[..32];
    }

    private static string? TryReadFirstExistingFile(params string[] paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path))
                {
                    var text = File.ReadAllText(path).Trim();
                    if (!string.IsNullOrEmpty(text))
                    {
                        return text;
                    }
                }
            }
            catch
            {
                // Ignore unreadable machine-id files
            }
        }
        return null;
    }

    private static string? TryReadWindowsMachineGuid()
    {
        try
        {
            var hklm = new IntPtr(unchecked((int)0x80000002));
            const int keyRead = 0x20019;
            const int keyWow6464Key = 0x0100;

            if (RegOpenKeyExW(hklm, @"SOFTWARE\Microsoft\Cryptography", 0, keyRead | keyWow6464Key, out var hKey) != 0)
            {
                return null;
            }

            try
            {
                uint type = 0;
                uint size = 0;
                if (RegQueryValueExW(hKey, "MachineGuid", IntPtr.Zero, ref type, null, ref size) != 0 || size == 0)
                {
                    return null;
                }

                var buffer = new byte[size];
                if (RegQueryValueExW(hKey, "MachineGuid", IntPtr.Zero, ref type, buffer, ref size) != 0)
                {
                    return null;
                }

                return Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
            }
            finally
            {
                RegCloseKey(hKey);
            }
        }
        catch
        {
            return null;
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(IntPtr hKey, string lpSubKey, int ulOptions, int samDesired, out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegQueryValueExW(IntPtr hKey, string lpValueName, IntPtr lpReserved, ref uint lpType, byte[]? lpData, ref uint lpcbData);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr hKey);

    public static bool TryParse(string? json, out Dictionary<string, string> headers)
    {
        headers = new(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var parsed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var request = new HttpRequestMessage { Content = new ByteArrayContent([]) };
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String
                    || !parsed.TryAdd(property.Name, property.Value.GetString()!)
                    || !TryAddHeader(request, property.Name, parsed[property.Name]))
                {
                    return false;
                }
            }

            headers = parsed;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException)
        {
            return false;
        }
    }

    public static HttpMessageHandler CreateHandler(HttpMessageHandler innerHandler,
        IReadOnlyDictionary<string, string>? headers)
    {
        return headers is { Count: > 0 } ? new RequestHeadersHandler(innerHandler, headers) : innerHandler;
    }

    public static HttpMessageHandler CreateHandler(HttpMessageHandler innerHandler,
        string userAgent, string acceptHeader,
        IReadOnlyDictionary<string, string>? headers)
    {
        var allHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        allHeaders["User-Agent"] = userAgent;
        allHeaders["Accept"] = acceptHeader;

        if (headers is { Count: > 0 })
        {
            foreach (var header in headers)
            {
                allHeaders[header.Key] = header.Value;
            }
        }

        return new RequestHeadersHandler(innerHandler, allHeaders);
    }

    private static bool TryAddHeader(HttpRequestMessage request, string name, string value)
    {
        if (value.Any(c => char.IsControl(c) && c != '\t'))
        {
            return false;
        }

        return request.Headers.TryAddWithoutValidation(name, value)
               || request.Content!.Headers.TryAddWithoutValidation(name, value);
    }

    private sealed class RequestHeadersHandler(
        HttpMessageHandler innerHandler,
        IReadOnlyDictionary<string, string> headers)
        : DelegatingHandler(innerHandler)
    {
        private bool _disposed;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            using var customHeaders = new HttpRequestMessage { Content = new ByteArrayContent([]) };
            foreach (var header in headers)
            {
                if (!TryAddHeader(customHeaders, header.Key, header.Value))
                {
                    throw new FormatException(ResUI.SubRequestHeadersInvalid);
                }
            }

            // Apply after each downloader's defaults, replacing headers without changing their values.
            foreach (var header in customHeaders.Headers.NonValidated)
            {
                request.Headers.Remove(header.Key);
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            foreach (var header in customHeaders.Content.Headers.NonValidated)
            {
                request.Content ??= new ByteArrayContent([]);
                request.Content.Headers.Remove(header.Key);
                request.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            return base.SendAsync(request, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposing || _disposed)
            {
                return;
            }
            _disposed = true;
            // DelegatingHandler skips disposing InnerHandler once a request has been sent,
            // so the wrapped download handlers would never be released. base.Dispose is not
            // called on purpose: it would release InnerHandler a second time when no request
            // has started yet.
            InnerHandler?.Dispose();
        }
    }
}
