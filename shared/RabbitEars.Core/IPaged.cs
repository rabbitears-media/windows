namespace RabbitEars.Core;

/// <summary>A list read a page at a time: the view asks for more as it scrolls near the end while HasMore.</summary>
public interface IPaged
{
    bool HasMore { get; }

    Task LoadMoreAsync();
}
