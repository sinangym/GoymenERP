namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// KLN-D41 / URT-D62: which of the asked label codes a stock label of the company already holds. A label keeps its code for good
/// (empty, scrapped and shipped labels included), as the unique index on company and code does. The answer is advice for the
/// screen and the code suggestion; that index stays the final guard. It carries no authority: the consumer fences before and after.
/// </summary>
public interface IInventoryLabelCodeRegisterReadPortV1
{
    /// <summary>The held codes among <paramref name="codes"/>, in a case-insensitive set. Throws when the company context is not
    /// the asked company: an empty answer would read as "free".</summary>
    Task<IReadOnlySet<string>> RegisteredAsync(
        Guid companyId, IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default);
}
