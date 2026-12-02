namespace MdmBilling.Services.Udil;

public class UdilOptions
{
    public bool UseFake { get; set; } = true;
    public int ConnectTimeoutSeconds { get; set; } = 15;
    public int CommandTimeoutSeconds { get; set; } = 60;

    // None, Preferred, Required
    public string SslMode { get; set; } = "Preferred";

    // Same as "Use Compressed Protocol" in SQLyog
    public bool UseCompression { get; set; } = false;

    // Set to true only if you get "Retrieval of the RSA public key is not enabled"
    public bool AllowPublicKeyRetrieval { get; set; } = false;
}