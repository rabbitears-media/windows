namespace RabbitEars.Core.Browse;

/// <summary>A heading and the tiles under it: one kind of result in Search, one kind of favorite.</summary>
public sealed record CardSection(string Key, string Title, IReadOnlyList<Card> Cards)
{
    public bool Equals(CardSection? other) =>
        other is not null && Key == other.Key && Title == other.Title && Cards.SequenceEqual(other.Cards);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Cards.Count);
}
