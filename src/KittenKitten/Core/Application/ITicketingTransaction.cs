namespace MeOwVERsE.KittenKitten.Core.Application;

// A synchronous operation owns a scope; disposal without Commit rolls it back.
public interface ITicketingTransaction
{
    ITicketingTransactionScope Begin();
}

public interface ITicketingTransactionScope : IDisposable
{
    void Commit();
}
