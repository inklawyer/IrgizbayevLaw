namespace IrgizbayevLaw.Core.Entities;

/// <summary>Client record. Contact details are stored separately in ClientContacts.</summary>
public sealed class Client
{
    public long ClientId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Iin { get; set; }
    public string? BirthDate { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public string CreatedAt { get; set; } = DateTime.UtcNow.ToString("O");
    public string UpdatedAt { get; set; } = DateTime.UtcNow.ToString("O");
    public bool IsArchived { get; set; }
    public ICollection<ClientContact> Contacts { get; set; } = new List<ClientContact>();
}
