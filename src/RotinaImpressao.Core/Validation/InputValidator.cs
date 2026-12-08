using System.Net;
using System.Text.RegularExpressions;

namespace RotinaImpressao.Core.Validation;

public static partial class InputValidator
{
    private static readonly char[] ForbiddenChars = ['\0', '\r', '\n', ';', '|', '&', '`', '$', '<', '>'];

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9\.\-]{0,252}$", RegexOptions.Compiled)]
    private static partial Regex HostnameRegex();

    [GeneratedRegex(@"^(\d{1,3}\.){3}\d{1,3}$", RegexOptions.Compiled)]
    private static partial Regex IPv4PatternRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_\-\.\:\/\\]{1,128}$", RegexOptions.Compiled)]
    private static partial Regex SafePortNameRegex();

    public static (bool IsValid, string? Error) ValidatePrinterName(string? printerName)
    {
        if (string.IsNullOrWhiteSpace(printerName))
            return (false, "O nome da impressora é obrigatório.");

        if (printerName.Length > 220)
            return (false, "O nome da impressora excede o limite permitido (220 caracteres).");

        if (printerName.IndexOfAny(['\0', '\r', '\n']) >= 0)
            return (false, "O nome da impressora contém caracteres inválidos.");

        return (true, null);
    }

    public static (bool IsValid, string? Error) ValidatePortName(string? portName)
    {
        if (string.IsNullOrWhiteSpace(portName))
            return (false, "O nome da porta é obrigatório.");

        var trimmed = portName.Trim();
        if (trimmed.Length > 128)
            return (false, "O nome da porta excede 128 caracteres.");

        if (trimmed.IndexOfAny(ForbiddenChars) >= 0)
            return (false, "O nome da porta contém caracteres não permitidos.");

        if (!SafePortNameRegex().IsMatch(trimmed))
            return (false, "O nome da porta deve conter apenas letras, números e os símbolos . _ - : / \\");

        return (true, null);
    }

    public static (bool IsValid, string? Error) ValidateHostOrIp(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return (false, "O endereço IP ou nome de anfitrião é obrigatório.");

        var trimmed = host.Trim();
        if (trimmed.IndexOfAny(ForbiddenChars) >= 0)
            return (false, "O endereço contém caracteres inválidos.");

        if (IPAddress.TryParse(trimmed, out _))
            return (true, null);

        if (HostnameRegex().IsMatch(trimmed))
            return (true, null);

        return (false, $"'{trimmed}' não é um endereço IP ou hostname válido.");
    }

    public static (bool IsValid, string? Error) ValidateTcpPort(int port)
    {
        if (port < 1 || port > 65535)
            return (false, "A porta TCP deve estar entre 1 e 65535.");

        return (true, null);
    }

    public static (bool IsValid, string? Error) ValidateSubnetPrefix(string? subnet)
    {
        if (string.IsNullOrWhiteSpace(subnet))
            return (true, null); // auto-detect

        var trimmed = subnet.Trim();
        // Accepts "192.168.1" or "192.168.1.0/24" or "192.168.1.10-192.168.1.50"
        var cidrMatch = Regex.Match(trimmed, @"^(\d{1,3}\.\d{1,3}\.\d{1,3})\.(\d{1,3})/(\d{1,2})$");
        if (cidrMatch.Success)
        {
            if (IPAddress.TryParse($"{cidrMatch.Groups[1].Value}.{cidrMatch.Groups[2].Value}", out _) &&
                int.TryParse(cidrMatch.Groups[3].Value, out int prefix) && prefix >= 22 && prefix <= 32)
            {
                return (true, null);
            }
            return (false, "Máscara CIDR inválida. Utilize um prefixo entre /22 e /32.");
        }

        if (IPAddress.TryParse(trimmed, out _))
            return (true, null);

        if (Regex.IsMatch(trimmed, @"^\d{1,3}\.\d{1,3}\.\d{1,3}$"))
        {
            if (IPAddress.TryParse($"{trimmed}.1", out _))
                return (true, null);
        }

        return (false, "Formato de rede inválido. Exemplo: 192.168.1.0/24 ou 192.168.1");
    }

    public static string SanitizeWqlLiteral(string input)
    {
        return input.Replace("\\", "\\\\").Replace("'", "\\'");
    }

    public static bool IsLikelyIPv4(string? text)
    {
        return !string.IsNullOrWhiteSpace(text) &&
               IPv4PatternRegex().IsMatch(text.Trim()) &&
               IPAddress.TryParse(text.Trim(), out var addr) &&
               addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;
    }

    public static (bool IsValid, string? Error) ValidateExportPath(string? filePath, params string[] allowedExtensions)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return (false, "O caminho do ficheiro é obrigatório.");

        try
        {
            var fullPath = Path.GetFullPath(filePath);
            if (allowedExtensions.Length > 0)
            {
                var ext = Path.GetExtension(fullPath).ToLowerInvariant();
                if (!allowedExtensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase)))
                    return (false, $"Extensão inválida. Esperada: {string.Join(", ", allowedExtensions)}");
            }
            return (true, null);
        }
        catch
        {
            return (false, "Caminho de ficheiro inválido.");
        }
    }
}
