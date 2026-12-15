namespace IrgizbayevLaw.Core.Entities;

public sealed class DeadlineLink
{
    public long DeadlineLinkId { get; set; }
    public long DeadlineId { get; set; }
    public long? ClientId { get; set; }
    public long? CaseId { get; set; }
    public long? AssignmentId { get; set; }
}
