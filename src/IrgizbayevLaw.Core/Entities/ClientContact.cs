namespace IrgizbayevLaw.Core.Entities;

public sealed class ClientContact
{
    public long ContactId { get; set; }
    public long ClientId { get; set; }
    public string ContactType { get; set; } = "Phone";
    public string ContactValue { get; set; } = string.Empty;
    public bool IsPrimary { get; set; }
    public Client? Client { get; set; }
}
