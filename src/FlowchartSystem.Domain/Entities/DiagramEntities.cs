using FlowchartSystem.Domain.Constants;

namespace FlowchartSystem.Domain.Entities;

public class Folder
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Theme { get; set; } = "teal";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public User Owner { get; set; } = null!;
    public ICollection<Diagram> Diagrams { get; set; } = new List<Diagram>();
}

public class Diagram
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public Guid OwnerId { get; set; }
    public Guid CreatorId { get; set; }
    public Guid? FolderId { get; set; }
    public int CurrentVersion { get; set; }
    public int SizeBytes { get; set; }
    public bool ShowGrid { get; set; } = true;
    public string Theme { get; set; } = "teal";
    public string? Thumbnail { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public User Owner { get; set; } = null!;
    public User Creator { get; set; } = null!;
    public Folder? Folder { get; set; }
    public DiagramContent? Content { get; set; }
    public ICollection<DiagramVersion> Versions { get; set; } = new List<DiagramVersion>();
    public ICollection<DiagramCollaborator> Collaborators { get; set; } = new List<DiagramCollaborator>();
    public ICollection<ShareSnapshot> ShareSnapshots { get; set; } = new List<ShareSnapshot>();
    public ICollection<ShareLink> ShareLinks { get; set; } = new List<ShareLink>();

    public bool IsRecycled => DeletedAt.HasValue;

    public bool IsExpiredInRecycleBin(DateTimeOffset now) =>
        DeletedAt.HasValue && DeletedAt.Value.AddDays(DomainLimits.RecycleRetentionDays) <= now;
}

public class DiagramContent
{
    public Guid DiagramId { get; set; }
    public string XmlContent { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }

    public Diagram Diagram { get; set; } = null!;
}

public class DiagramVersion
{
    public Guid Id { get; set; }
    public Guid DiagramId { get; set; }
    public int VersionNumber { get; set; }
    public Guid AuthorId { get; set; }
    public int SizeBytes { get; set; }
    public bool ShowGrid { get; set; } = true;
    public string? Thumbnail { get; set; }
    public string XmlContent { get; set; } = string.Empty;
    public bool IsRollback { get; set; }
    public int? RolledBackFromVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Diagram Diagram { get; set; } = null!;
    public User Author { get; set; } = null!;
}
