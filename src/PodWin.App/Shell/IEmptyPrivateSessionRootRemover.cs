namespace PodWin.App;

internal interface IEmptyPrivateSessionRootRemover
{
    string GetEmptyPrivateSessionRootPath();
    void RemoveEmptyPrivateSessionRoot();
}
