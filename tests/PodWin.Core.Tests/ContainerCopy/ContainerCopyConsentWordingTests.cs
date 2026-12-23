using System.Xml.Linq;

namespace PodWin.Core.Tests;

/// <summary>
/// What a copy into a container does to what is already there. WSLc offers no way to prevent it, so the review and the
/// help text of the folder field say it in these words, in every language. A translation that loses a sentence fails here.
/// </summary>
public sealed class ContainerCopyConsentWordingTests
{
    public static TheoryData<string, string> Notices => new()
    {
        {
            "en-US",
            "Files with the same names in the container are replaced. If a folder there has the name of a file that you send, " +
            "the folder is deleted with everything in it. A folder with the same name as yours keeps its other files, and its " +
            "owner becomes root."
        },
        {
            "de-DE",
            "Dateien mit denselben Namen im Container werden ersetzt. Hat dort ein Ordner den Namen einer Datei, die Sie senden, " +
            "wird der Ordner mit allem Inhalt gelöscht. Ein Ordner, der so heißt wie Ihrer, behält seine anderen Dateien, und " +
            "sein Besitzer wird root."
        },
        {
            "es-ES",
            "Los archivos con el mismo nombre en el contenedor se reemplazan. Si allí una carpeta tiene el nombre de un archivo " +
            "que usted envía, la carpeta se elimina con todo su contenido. Una carpeta con el mismo nombre que la suya conserva " +
            "sus otros archivos, y su propietario pasa a ser root."
        },
        {
            "fr-FR",
            "Les fichiers de même nom dans le conteneur sont remplacés. Si un dossier de ce conteneur porte le nom d'un fichier " +
            "que vous envoyez, il est supprimé avec tout son contenu. Un dossier de même nom que le vôtre conserve ses autres " +
            "fichiers, et son propriétaire devient root."
        },
        {
            "ja-JP",
            "コンテナー内の同じ名前のファイルは置き換えられます。送信するファイルと同じ名前のフォルダーがコンテナー内にある場合、" +
            "そのフォルダーは中身ごと削除されます。送信するフォルダーと同じ名前のフォルダーは、ほかのファイルが残り、" +
            "所有者は root になります。"
        }
    };

    [Theory]
    [MemberData(nameof(Notices))]
    public void TheReviewAndTheHelpOfTheFolderFieldSayWhatACopyIntoAContainerReplacesAndDeletes(string locale, string notice)
    {
        var resources = Read(locale);

        Assert.Equal(notice, resources["ContainerCopyToReplaceNotice"]);
        Assert.Contains(notice, resources["ContainerCopyToReviewExplanation"], StringComparison.Ordinal);
        Assert.Contains(notice, resources["ContainerCopyToFolder.AutomationProperties.HelpText"], StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Read(string locale) =>
        XDocument.Load(Path.Combine(RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw")).Root!
            .Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }
}
