namespace ParentalControl.Server.Web;

/// <summary>The QR code of the TOTP setup as a PNG, as the Admin app on the PC makes it (<c>TotpService</c>).</summary>
public static class QrCode
{
    public static byte[] Png(string text, int pixelsPerModule = 5)
    {
        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        return new QRCoder.PngByteQRCode(data).GetGraphic(pixelsPerModule);
    }
}
