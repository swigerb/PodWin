namespace PodWin.Presentation;

public interface IDestinationConfirmation
{
    Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token);
}
