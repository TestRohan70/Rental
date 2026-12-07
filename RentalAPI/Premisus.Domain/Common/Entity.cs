using System.Collections.Generic;

namespace Premisus.Domain.Common;

public interface IDomainEvent
{
    DateTime OccurredOnUtc { get; }
}

public abstract class Entity
{
    public int Id { get; protected set; }
}

public abstract class AggregateRoot : Entity
{
    private readonly List<IDomainEvent> _domainEvents = new();

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    protected void AddDomainEvent(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public void ClearDomainEvents() => _domainEvents.Clear();
}
