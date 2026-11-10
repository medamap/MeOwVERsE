namespace MeOwVERsE.Common.Domain;

public readonly record struct EntityId(Guid Value)
{
    public static EntityId New() => new(Guid.NewGuid());

    public static EntityId Parse(string value) => new(Guid.Parse(value));

    public override string ToString() => Value.ToString();
}
