using System.ComponentModel.DataAnnotations;

namespace MdmBilling.ViewModels;

// Only what is needed to connect: IP address, port, username and password.
public class ServerFormModel
{
    public int Id { get; set; }

    [Required, StringLength(100), Display(Name = "Server name")]
    public string Name { get; set; } = "";

    [Required, StringLength(100), Display(Name = "IP address")]
    public string IpAddress { get; set; } = "";

    [Range(1, 65535)]
    public int Port { get; set; } = 3306;

    [Required]
    public string Username { get; set; } = "";

    // Required for a new server. On edit, blank means keep the saved password.
    [DataType(DataType.Password)]
    public string? Password { get; set; }

    [StringLength(100), Display(Name = "Database (optional)")]
    public string? DatabaseName { get; set; }
}