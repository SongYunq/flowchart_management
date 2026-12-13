using FlowchartSystem.Domain.Constants;

namespace FlowchartSystem.Domain.Entities;

public class DiagramCollaborator
{
    public Guid DiagramId { get; set; }
    public Guid UserId { get; set; }
    public string Access { get; set; } = CollaboratorAccessLevels.View;
    public DateTimeOffset GrantedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Diagram Diagram { get; set; } = null!;
    public User User { get; set; } = null!;
}

public class ShareSnapshot
{
    public Guid Id { get; set; }
    public Guid DiagramId { get; set; }
    public int SourceVersion { get; set; }
    public int SizeBytes { get; set; }
    public bool ShowGrid { get; set; } = true;
    public string XmlContent { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    public Diagram Diagram { get; set; } = null!;
    public ICollection<ShareLink> ShareLinks { get; set; } = new List<ShareLink>();
}

public class ShareLink
{
    public Guid Id { get; set; }
    public Guid DiagramId { get; set; }
    public Guid CreatedByOwnerId { get; set; }
    public string Token { get; set; } = string.Empty;
    public string Mode { get; set; } = ShareModes.Latest;
    public int? FixedVersion { get; set; }
    public Guid? SnapshotId { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public long VisitCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Diagram Diagram { get; set; } = null!;
    public User CreatedByOwner { get; set; } = null!;
    public ShareSnapshot? Snapshot { get; set; }

    public string GetStatus(DateTimeOffset now)
    {
        if (RevokedAt.HasValue) return ShareLinkStatuses.Revoked;
        if (ExpiresAt.HasValue && ExpiresAt.Value <= now) return ShareLinkStatuses.Expired;
        return ShareLinkStatuses.Active;
    }

    public bool IsActive(DateTimeOffset now) => GetStatus(now) == ShareLinkStatuses.Active;
}

public class AuditLog
{
    public Guid Id { get; set; }
    public Guid? OperatorId { get; set; }
    public string OperatorUsername { get; set; } = string.Empty;
    public string OperatorName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    public User? Operator { get; set; }
}
