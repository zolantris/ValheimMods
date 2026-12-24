using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using ValheimVehicles.Serialization.Snapshots;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests;

[TestFixture]
public class VehicleGuiServicesTests
{
  [Test]
  public async Task RemoteVehiclePackService_ListsGitHubAndThunderstore_AndDownloadsSanitized()
  {
    Assert.Throws<ArgumentNullException>(() => new RemoteVehiclePackService(null!));
    Assert.Throws<ArgumentNullException>(() => RemoteVehiclePackService.BuildGitHubContentsUrl(null!));

    var http = Substitute.For<IRemoteHttpClient>();
    var service = new RemoteVehiclePackService(http);

    var defaultSrc = RemoteVehiclePackService.CreateDefaultValheimModsSource();
    var ghUrl = RemoteVehiclePackService.BuildGitHubContentsUrl(defaultSrc);
    Assert.That(defaultSrc.Path, Is.EqualTo("vehicle-snapshots"));
    Assert.That(ghUrl, Does.Contain("api.github.com/repos/zolantris/ValheimMods/contents/vehicle-snapshots?ref=main"));

    http.GetStringAsync(ghUrl).Returns(Task.FromResult(
      "[{\"type\":\"dir\",\"name\":\"sub\"},{\"type\":\"file\",\"name\":\"readme.md\",\"download_url\":\"http://x/r.md\"},{\"type\":\"file\",\"name\":\"vehicle-snapshot.schema.json\",\"download_url\":\"http://x/schema.json\"},{\"type\":\"file\",\"name\":\"drakkar.json\",\"download_url\":\"http://x/drakkar.json\"},{\"type\":\"file\",\"name\":\"empty.json\",\"download_url\":\"\"}]"));

    var ghList = await service.ListVehiclesAsync(defaultSrc);
    Assert.That(ghList.Count, Is.EqualTo(1));
    Assert.That(ghList[0].Name, Is.EqualTo("drakkar"));
    Assert.That(ghList[0].OriginType, Is.EqualTo(VehicleSnapshotOriginType.GitHub));

    // Thunderstore manifest
    var tsSrc = new RemoteVehiclePackSource
    {
      OriginType = VehicleSnapshotOriginType.Thunderstore,
      PackName = "CommunityPack",
      ManifestUrl = "https://thunderstore.io/pack/manifest.json"
    };
    http.GetStringAsync(tsSrc.ManifestUrl).Returns(Task.FromResult(
      "{\"vehicles\":[{\"name\":\"Skiff\",\"url\":\"https://ts/skiff.json\"},{\"name\":\"\",\"url\":\"\"}]}"));
    var tsList = await service.ListVehiclesAsync(tsSrc);
    Assert.That(tsList.Count, Is.EqualTo(1));
    Assert.That(tsList[0].Name, Is.EqualTo("Skiff"));
    Assert.That(tsList[0].OriginType, Is.EqualTo(VehicleSnapshotOriginType.Thunderstore));

    // Download & sanitize valid
    var validJson = "{\"SchemaVersion\":2,\"ModVersion\":\"3.0.0\",\"VehicleName\":\"Drakkar\",\"Pieces\":[]}";
    http.GetContentLengthAsync("http://x/drakkar.json").Returns(Task.FromResult<long?>(validJson.Length));
    http.GetStringAsync("http://x/drakkar.json").Returns(Task.FromResult(validJson));

    var dl = await service.DownloadAndSanitizeAsync(ghList[0]);
    Assert.That(dl.Success, Is.True);
    Assert.That(dl.Document, Is.Not.Null);
    Assert.That(dl.Document!.Origin.PackName, Is.EqualTo("ValheimMods Official"));
    Assert.That(dl.SerializedJson, Does.Contain("Drakkar"));

    var legacyJson = "{\"ModVersion\":\"6.0.0\",\"VehicleName\":\"\",\"Pieces\":[{\"Position\":{\"x\":1.2,\"y\":2.3,\"z\":3.4},\"Rotation\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},\"PrefabName\":\"ValheimVehicles_Ship_Hull_Wood\",\"PrefabId\":123,\"RopeData\":{\"Connections\":[]}}]}";
    http.GetContentLengthAsync("http://x/legacy.json").Returns(Task.FromResult<long?>(legacyJson.Length));
    http.GetStringAsync("http://x/legacy.json").Returns(Task.FromResult(legacyJson));
    var legacyDl = await service.DownloadAndSanitizeAsync(new RemoteVehicleDescriptor
    {
      Name = "LegacyShip",
      DownloadUrl = "http://x/legacy.json",
      PackName = "ValheimMods Official",
      OriginType = VehicleSnapshotOriginType.GitHub,
      OriginSource = "zolantris/ValheimMods@main"
    });
    Assert.That(legacyDl.Success, Is.True);
    Assert.That(legacyDl.SerializedJson, Does.Contain("\"RopeData\""));
    Assert.That(legacyDl.SerializedJson, Does.Contain("\"PrefabName\": \"ValheimVehicles_Ship_Hull_Wood\""));

    // Oversized remote file rejected
    http.GetContentLengthAsync("http://x/huge.json").Returns(Task.FromResult<long?>(VehicleSnapshotSchema.MaxJsonByteLength + 1));
    var hugeDl = await service.DownloadAndSanitizeAsync(new RemoteVehicleDescriptor { Name = "Huge", DownloadUrl = "http://x/huge.json" });
    Assert.That(hugeDl.Success, Is.False);
    Assert.That(hugeDl.ErrorMessage, Does.Contain("exceeds max size"));

    // Invalid JSON rejected
    http.GetContentLengthAsync("http://x/bad.json").Returns(Task.FromResult<long?>(10));
    http.GetStringAsync("http://x/bad.json").Returns(Task.FromResult("{broken"));
    var badDl = await service.DownloadAndSanitizeAsync(new RemoteVehicleDescriptor { Name = "Bad", DownloadUrl = "http://x/bad.json" });
    Assert.That(badDl.Success, Is.False);

    // Null descriptor
    var nullDl = await service.DownloadAndSanitizeAsync(null!);
    Assert.That(nullDl.Success, Is.False);
    Assert.ThrowsAsync<ArgumentNullException>(() => service.ListVehiclesAsync(null!));
  }

  [Test]
  public void MarkdownDocumentParser_ParsesBlocks_EnforcesImageLimit_AndNeverEmbedsVideos()
  {
    Assert.That(MarkdownDocumentParser.Parse(null), Is.Empty);
    Assert.That(MarkdownDocumentParser.CanEmbedImage(null), Is.False);
    Assert.That(MarkdownDocumentParser.CanEmbedImage(0), Is.False);
    Assert.That(MarkdownDocumentParser.CanEmbedImage(MarkdownDocumentParser.MaxEmbeddedImageBytes), Is.True);
    Assert.That(MarkdownDocumentParser.CanEmbedImage(MarkdownDocumentParser.MaxEmbeddedImageBytes + 1), Is.False);

    Assert.That(MarkdownDocumentParser.IsVideoUrl(null), Is.False);
    Assert.That(MarkdownDocumentParser.IsVideoUrl("https://youtu.be/abc"), Is.True);
    Assert.That(MarkdownDocumentParser.IsVideoUrl("https://youtube.com/watch?v=123"), Is.True);
    Assert.That(MarkdownDocumentParser.IsVideoUrl("https://example.com/clip.mp4"), Is.True);
    Assert.That(MarkdownDocumentParser.IsVideoUrl("https://example.com/pic.png"), Is.False);
    Assert.That(MarkdownDocumentParser.IsSubReadmeLink(null), Is.False);

    var md = string.Join("\n", new[]
    {
      "# Title",
      "## Section",
      "### Sub",
      "- Bullet 1",
      "* Bullet 2",
      "```csharp",
      "var x = 1;",
      "```",
      "![Ship](https://raw.githubusercontent.com/a/b/main/ship.png)",
      "![Demo](https://youtu.be/demo123)",
      "[Install Guide](docs/INSTALL.md)",
      "[YouTube](https://youtube.com/watch?v=xyz)",
      "Plain paragraph text.",
      "```",
      "unclosed code"
    });

    var blocks = MarkdownDocumentParser.Parse(md);
    Assert.That(blocks[0].Kind, Is.EqualTo(MarkdownBlockKind.Heading));
    Assert.That(blocks[0].HeadingLevel, Is.EqualTo(1));
    Assert.That(blocks[1].HeadingLevel, Is.EqualTo(2));
    Assert.That(blocks[2].HeadingLevel, Is.EqualTo(3));
    Assert.That(blocks[3].Kind, Is.EqualTo(MarkdownBlockKind.BulletItem));
    Assert.That(blocks[4].Kind, Is.EqualTo(MarkdownBlockKind.BulletItem));
    Assert.That(blocks[5].Kind, Is.EqualTo(MarkdownBlockKind.CodeBlock));
    Assert.That(blocks[6].Kind, Is.EqualTo(MarkdownBlockKind.Image));
    Assert.That(blocks[7].Kind, Is.EqualTo(MarkdownBlockKind.ExternalLink));
    Assert.That(blocks[7].IsVideoLink, Is.True);
    Assert.That(blocks[8].Kind, Is.EqualTo(MarkdownBlockKind.SubReadmeLink));
    Assert.That(blocks[8].Url, Is.EqualTo("docs/INSTALL.md"));
    Assert.That(blocks[9].Kind, Is.EqualTo(MarkdownBlockKind.ExternalLink));
    Assert.That(blocks[9].IsVideoLink, Is.True);
    Assert.That(blocks[10].Kind, Is.EqualTo(MarkdownBlockKind.Paragraph));
    Assert.That(blocks[11].Kind, Is.EqualTo(MarkdownBlockKind.CodeBlock));

    // HTML tables, <img> with width, and Markdown pipe tables
    var htmlTableMd = @"
<table>
<tr>
  <th>Name</th>
  <th>Icon</th>
</tr>
<tr>
  <td>Cannon</td>
  <td><img src=""https://raw.githubusercontent.com/zolantris/ValheimMods/main/cannon.png"" width=""200"" alt=""Cannon""/></td>
</tr>
<tr></tr>
</table>
<img src=""https://example.com/banner.png"" width=""120"" alt=""Banner""/>
| ColA | ColB |
| --- | --- |
| Val1 | Val2 |";

    var tableBlocks = MarkdownDocumentParser.Parse(htmlTableMd);
    Assert.That(tableBlocks.Count, Is.EqualTo(5));
    Assert.That(tableBlocks[0].Kind, Is.EqualTo(MarkdownBlockKind.TableRow));
    Assert.That(tableBlocks[0].Cells[0].IsHeader, Is.True);
    Assert.That(tableBlocks[1].Kind, Is.EqualTo(MarkdownBlockKind.TableRow));
    Assert.That(tableBlocks[1].Cells[1].ImageUrl, Does.Contain("cannon.png"));
    Assert.That(tableBlocks[1].Cells[1].ImageWidth, Is.EqualTo(200));
    Assert.That(tableBlocks[1].Cells[1].ImageAlt, Is.EqualTo("Cannon"));
    Assert.That(tableBlocks[2].Kind, Is.EqualTo(MarkdownBlockKind.Image));
    Assert.That(tableBlocks[2].ImageWidth, Is.EqualTo(120));
    Assert.That(tableBlocks[3].Kind, Is.EqualTo(MarkdownBlockKind.TableRow));
    Assert.That(tableBlocks[4].Kind, Is.EqualTo(MarkdownBlockKind.TableRow));

    // Changelog comments stripped, inline bold/italic/code formatted, and inline links extracted
    var changelogMd = @"<!-- CHANGELOG:START -->
### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(`valheimvehicles`): anchor stability ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb))
<!-- CHANGELOG:END -->";

    var clBlocks = MarkdownDocumentParser.Parse(changelogMd);
    Assert.That(clBlocks.Count, Is.EqualTo(3));
    Assert.That(clBlocks[0].Kind, Is.EqualTo(MarkdownBlockKind.Heading));
    Assert.That(clBlocks[0].Links.Count, Is.EqualTo(1));
    Assert.That(clBlocks[0].Links[0].Label, Is.EqualTo("Docs"));
    Assert.That(clBlocks[1].Text, Does.Contain("<i>"));
    Assert.That(clBlocks[1].Links[0].Label, Is.EqualTo("ValheimRAFT-v5.1.3"));
    Assert.That(clBlocks[2].Text, Does.Contain("<b>2026-12-11</b>"));
    Assert.That(clBlocks[2].Text, Does.Contain("<color=#9BE7A8>valheimvehicles</color>"));
    Assert.That(clBlocks[2].Links[0].Label, Is.EqualTo("1f3b1edb"));

    // Reference comments [//]: # (...) ignored, and table cell code + <br> formatted
    var refAndTableMd = "[//]: # (## Build Status)\n| `rotate` | admin | Line1<br><br>Line2 |";
    var rtBlocks = MarkdownDocumentParser.Parse(refAndTableMd);
    Assert.That(rtBlocks.Count, Is.EqualTo(1));
    Assert.That(rtBlocks[0].Kind, Is.EqualTo(MarkdownBlockKind.TableRow));
    Assert.That(rtBlocks[0].Cells[0].Text, Does.Contain("<color=#9BE7A8>rotate</color>"));
    Assert.That(rtBlocks[0].Cells[2].Text, Is.EqualTo("Line1\n\nLine2"));

    // Multi-line wrapped paragraphs and bullets join into single blocks + emoji shortcodes
    var wrappedMd = ":warning: Warning. Reading on\n[Repo](https://github.com/zolantris/ValheimMods)\nrepo :warning:\n\n- There likely will\n  be features listed.";
    var wrappedBlocks = MarkdownDocumentParser.Parse(wrappedMd);
    Assert.That(wrappedBlocks.Count, Is.EqualTo(2));
    Assert.That(wrappedBlocks[0].Kind, Is.EqualTo(MarkdownBlockKind.Paragraph));
    Assert.That(wrappedBlocks[0].Text, Does.Contain("⚠ Warning. Reading on"));
    Assert.That(wrappedBlocks[0].Links.Count, Is.EqualTo(1));
    Assert.That(wrappedBlocks[1].Kind, Is.EqualTo(MarkdownBlockKind.BulletItem));
    Assert.That(wrappedBlocks[1].Text, Is.EqualTo("There likely will be features listed."));
  }

  [Test]
  public void ModBinaryInfoService_EvaluatesOkOutdatedAndMissingBinaries()
  {
    var defaults = ModBinaryInfoService.GetDefaultRequiredBinaries("3.2.0");
    Assert.That(defaults.Count, Is.EqualTo(4));
    foreach (var spec in defaults)
    {
      Assert.That(spec.AssemblyName, Is.Not.EqualTo("ValheimVehicles.SharedScripts"));
    }
    Assert.That(ModBinaryInfoService.GetDefaultRequiredBinaries("")[0].MinVersion, Is.EqualTo("1.0.0"));

    Assert.That(ModBinaryInfoService.EvaluateBinaries(null!, null), Is.Empty);

    var required = new[]
    {
      new RequiredBinarySpec("ValheimVehicles", "3.2.0"),
      new RequiredBinarySpec("ZdoWatcher", "1.5.0"),
      new RequiredBinarySpec("DynamicLocations", "1.0.0"),
      new RequiredBinarySpec("CustomTag", "dev-build")
    };

    var detected = new Dictionary<string, string>
    {
      ["ValheimVehicles"] = "3.2.0-beta1",
      ["ZdoWatcher"] = "1.2.0",
      ["CustomTag"] = "dev-build"
    };

    var reports = ModBinaryInfoService.EvaluateBinaries(required, detected);
    Assert.That(reports[0].Status, Is.EqualTo(BinaryVersionStatus.Ok));
    Assert.That(reports[1].Status, Is.EqualTo(BinaryVersionStatus.Outdated));
    Assert.That(reports[2].Status, Is.EqualTo(BinaryVersionStatus.Missing));
    Assert.That(reports[3].Status, Is.EqualTo(BinaryVersionStatus.Ok));
  }

  [Test]
  public void VehicleSailRemovalService_EnforcesAdmin_HandlesNull_AndReportsCount()
  {
    Assert.That(VehicleSailRemovalService.SailDeletionCubeWarning, Does.Contain("Sail Deletion Cube"));

    var target = Substitute.For<IVehicleSailTarget>();
    target.DeleteAllSails().Returns(4);

    var nonAdmin = VehicleSailRemovalService.DeleteAllSails(target, isAdmin: false);
    Assert.That(nonAdmin.Success, Is.False);
    Assert.That(nonAdmin.Message, Does.StartWith("Error:"));
    target.DidNotReceive().DeleteAllSails();

    var noTarget = VehicleSailRemovalService.DeleteAllSails(null, isAdmin: true);
    Assert.That(noTarget.Success, Is.False);
    Assert.That(noTarget.Message, Does.StartWith("Error:"));

    var deleted = VehicleSailRemovalService.DeleteAllSails(target, isAdmin: true);
    Assert.That(deleted.Success, Is.True);
    Assert.That(deleted.DeletedCount, Is.EqualTo(4));
    Assert.That(deleted.Message, Does.Contain("4"));

    target.DeleteAllSails().Returns(0);
    var zero = VehicleSailRemovalService.DeleteAllSails(target, isAdmin: true);
    Assert.That(zero.Success, Is.True);
    Assert.That(zero.DeletedCount, Is.EqualTo(0));
  }

  [Test]
  public void RemotePackSourceRegistry_AddsRemovesAndSerializesGitHubAndThunderstoreSources()
  {
    var reg = new RemotePackSourceRegistry();
    Assert.That(reg.Sources.Count, Is.EqualTo(1));
    Assert.That(reg.RemoveAt(0), Is.False); // default source protected
    Assert.That(reg.Sources[0].Path, Is.EqualTo("vehicle-snapshots"));

    Assert.That(reg.AddGitHubSource("Bad", "noslash", "dev", "vehicle-snapshots", out _), Is.False);
    Assert.That(reg.AddGitHubSource("Bad2", "a/b/c", "dev", "vehicle-snapshots", out _), Is.False);
    Assert.That(reg.AddGitHubSource("Dev Branch", "zolantris/ValheimMods", "feat/vehicle-gui", "vehicle-snapshots", out _), Is.True);
    Assert.That(reg.Sources[1].Branch, Is.EqualTo("feat/vehicle-gui"));

    Assert.That(reg.AddThunderstoreSource("BadTS", "ftp://nope", out _), Is.False);
    Assert.That(reg.AddThunderstoreSource("TS Pack", "https://thunderstore.io/pack/manifest.json", out _), Is.True);

    var json = reg.SerializeJson();
    var restored = new RemotePackSourceRegistry();
    restored.LoadFromJson(null);
    restored.LoadFromJson("[]");
    restored.LoadFromJson(json);
    Assert.That(restored.Sources.Count, Is.EqualTo(3));
    Assert.That(restored.RemoveAt(1), Is.True);
    Assert.That(restored.Sources.Count, Is.EqualTo(2));

    var migratedDefault = new RemotePackSourceRegistry();
    migratedDefault.LoadFromJson(
      "[{\"OriginType\":1,\"PackName\":\"ValheimMods Official\",\"Owner\":\"zolantris\",\"Repo\":\"ValheimMods\",\"Branch\":\"main\",\"Path\":\"vehicles\"}]");
    Assert.That(migratedDefault.Sources[0].Path, Is.EqualTo("vehicle-snapshots"));
  }
}
