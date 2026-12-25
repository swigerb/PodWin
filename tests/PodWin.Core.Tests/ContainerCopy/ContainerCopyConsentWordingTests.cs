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

    public static TheoryData<string, string> Consequences => new()
    {
        { "en-US", "Can replace or delete items in the container." },
        { "de-DE", "Kann Elemente im Container ersetzen oder löschen." },
        { "es-ES", "Puede reemplazar o eliminar elementos del contenedor." },
        { "fr-FR", "Peut remplacer ou supprimer des éléments du conteneur." },
        { "ja-JP", "コンテナー内の項目を置き換えたり削除したりすることがあります。" }
    };

    [Theory]
    [MemberData(nameof(Consequences))]
    public void TheReviewOfACopyIntoAContainerHasItsShortConsequenceInEveryLanguage(string locale, string consequence)
    {
        Assert.Equal(consequence, Read(locale)["ContainerCopyToReviewTag"]);
    }

    // PodWin packs the files into a private file on this PC first, because WSLc needs a file. The review has to say so, and that
    // the file is deleted, in the first sentence of the explanation.
    public static TheoryData<string, string> Packing => new()
    {
        {
            "en-US",
            "PodWin packs exactly this file or folder into a private temporary file on this PC, sends it into the folder of the " +
            "container, and then deletes the temporary file."
        },
        {
            "de-DE",
            "PodWin packt genau diese Datei bzw. diesen Ordner in eine private temporäre Datei auf diesem PC, sendet sie in den " +
            "Ordner des Containers und löscht die temporäre Datei danach."
        },
        {
            "es-ES",
            "PodWin empaqueta exactamente este archivo o esta carpeta en un archivo temporal privado de este equipo, lo envía a la " +
            "carpeta del contenedor y después elimina el archivo temporal."
        },
        {
            "fr-FR",
            "PodWin empaquette exactement ce fichier ou ce dossier dans un fichier temporaire privé sur ce PC, l'envoie dans le " +
            "dossier du conteneur, puis supprime le fichier temporaire."
        },
        {
            "ja-JP",
            "PodWin は、このファイルまたはフォルダーだけを、この PC 上の非公開の一時ファイルにまとめ、コンテナー内の指定した" +
            "フォルダーに送ってから、その一時ファイルを削除します。"
        }
    };

    [Theory]
    [MemberData(nameof(Packing))]
    public void TheReviewOfACopyIntoAContainerSaysFirstThatItPacksAPrivateTemporaryFileAndDeletesIt(string locale, string sentence)
    {
        Assert.StartsWith(sentence, Read(locale)["ContainerCopyToReviewExplanation"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void ThePathOfAFileThatMayBeCutOffIsInTheSentenceOfEveryLanguage(string locale)
    {
        var resources = Read(locale);

        Assert.Contains("{0}", resources["ContainerCopyToIncomplete"], StringComparison.Ordinal);
        Assert.DoesNotContain("{1}", resources["ContainerCopyToIncomplete"], StringComparison.Ordinal);
        // The title that both directions share is not the one of the container that stopped.
        Assert.NotEqual(resources["ContainerCopyStoppedTitle"], resources["ContainerCopyPodWinStoppedTitle"]);
        Assert.NotEqual(resources["ContainerCopyToRefusedTitle"], resources["ContainerCopyPodWinStoppedTitle"]);
    }

    [Fact]
    public void TheGermanTextsSayThatPodWinStoppedAndNameAJunctionAsWindowsDoes()
    {
        var german = Read("de-DE");

        // "PodWin wurde angehalten" read as if something else had stopped PodWin.
        Assert.Equal(
            "Etwas hat einen Ordner geändert, in den PodWin geschrieben hat. Daher hat PodWin angehalten.",
            german["ContainerCopyReasonFolderChanged"]);
        Assert.Equal(
            "Etwas hat sich geändert, während PodWin es gelesen hat. Daher hat PodWin angehalten.",
            german["ContainerCopyUploadReasonChanged"]);
        Assert.Contains("Verzeichnisverbindung", german["ContainerCopyUploadReasonLink"], StringComparison.Ordinal);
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
