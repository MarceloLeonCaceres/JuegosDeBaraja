namespace Baraja.Interfaces;

public interface IDealer
{
    int RemainingCards { get; }
    void ResetAndShuffle();
    Result<Card> Deal();
    Result<List<Card>> DealMany(int count);
    IReadOnlyList<Card> PeekMany(int count);
    void Return(Card card);
}

