using MeOwVERsE.Nyajesty.Board.Domain;
namespace MeOwVERsE.Nyajesty.Board.Application;

// Presentation speaks only to this API client and the rebuildable cache.
public interface IBoardApi
{
    BoardSnapshot List();
    TicketDetail Get(string id);
    void Execute(string id, BossOperation operation);
}
