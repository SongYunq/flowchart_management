using System.Text;
using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>F1 导出 .drawio、F2 导入 .drawio（R10 原样往返、T4 / T8）。</summary>
public sealed class F_ImportExportTests : BlackBoxTestBase
{
    public F_ImportExportTests(BlackBoxFactory factory) : base(factory) { }

    private Task<HttpResponseMessage> ImportAsync(ApiSession user, MultipartFormDataContent content) =>
        user.PostMultipart("/api/v1/diagrams/import", content);

    // ───────────── F1 导出 ─────────────

    [Fact(DisplayName = "BB-F1-01 所有者导出 .drawio，文件内容与原始 XML 逐字节一致")]
    public async Task F1_01_OwnerExport_ByteIdentical()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 2);

        var response = await owner.Get($"/api/v1/diagrams/{id}/export");
        Assert.Equal(Ok, response.StatusCode);
        Assert.Contains("xml", response.Content.Headers.ContentType?.MediaType ?? string.Empty);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(Utf8(xmls[1]), await response.Content.ReadAsByteArrayAsync());
    }

    [Fact(DisplayName = "BB-F1-02 编辑协作者可以导出 .drawio")]
    public async Task F1_02_EditorCanExport()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        var response = await editor.Get($"/api/v1/diagrams/{id}/export");
        Assert.Equal(Ok, response.StatusCode);
        Assert.Equal(Utf8(xmls[0]), await response.Content.ReadAsByteArrayAsync());
    }

    [Fact(DisplayName = "BB-F1-03 查看协作者、无权用户和管理员均不能通过后端请求导出")]
    public async Task F1_03_UnauthorizedExportDenied()
    {
        var owner = await NewUserAsync();
        var viewer = await NewUserAsync();
        var stranger = await NewUserAsync();
        var admin = await AdminAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, viewer.UserId, "view");

        await viewer.Get($"/api/v1/diagrams/{id}/export").ShouldBeDeniedWithoutContent();
        await stranger.Get($"/api/v1/diagrams/{id}/export").ShouldBeDeniedWithoutContent();
        await admin.Get($"/api/v1/diagrams/{id}/export").ShouldBeDeniedWithoutContent();
        await Anonymous().Get($"/api/v1/diagrams/{id}/export").ShouldFail(Unauthorized, "UNAUTHORIZED");
    }

    [Fact(DisplayName = "BB-F1-04 尚未保存过的图不能导出")]
    public async Task F1_04_UnsavedDiagram_CannotExport()
    {
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));

        await owner.Get($"/api/v1/diagrams/{id}/export").ShouldFail(BadRequest, "DIAGRAM_NOT_SAVED");
    }

    // ───────────── F2 导入 ─────────────

    [Fact(DisplayName = "BB-F2-01 导入 .drawio 生成一张本人拥有的私有新图，内容与源文件逐字节一致")]
    public async Task F2_01_Import_CreatesPrivateIdenticalDiagram()
    {
        var owner = await NewUserAsync();
        var stranger = await NewUserAsync();
        var baseName = Uniq("导入样例");
        // 带缩进、CRLF 换行与 XML 声明的源文件，用于检测服务端是否改写格式
        var source = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
                     DrawioSamples.Diagram("导入节点").Replace("<root>", "<root>\r\n    ") + "\r\n";
        var bytes = Utf8(source);

        var created = await ImportAsync(owner, DrawioFile(bytes, $"{baseName}.drawio")).ShouldBe(Created);
        var id = Id(created);
        Assert.Equal(baseName, created.Str("title"));
        Assert.Equal(1, created.Int("currentVersion"));
        Assert.True(created.Bool("isOwner"));

        Assert.Equal(source, (await GetDiagramAsync(owner, id)).Str("xml"));
        Assert.True(ContainsId(await ListDiagramsAsync(owner), id));
        await stranger.Get($"/api/v1/diagrams/{id}").ShouldBeDeniedWithoutContent();

        var exported = await owner.Get($"/api/v1/diagrams/{id}/export");
        Assert.Equal(bytes, await exported.Content.ReadAsByteArrayAsync());
    }

    [Fact(DisplayName = "BB-F2-02 导入时可指定标题与目标文件夹")]
    public async Task F2_02_ImportWithTitleAndFolder()
    {
        var owner = await NewUserAsync();
        var folder = await CreateFolderAsync(owner);
        var title = Uniq("指定标题");

        var created = await ImportAsync(owner, DrawioFile(Utf8(DrawioSamples.Diagram("a")), "任意文件名.drawio", title, Id(folder)))
            .ShouldBe(Created);

        Assert.Equal(title, created.Str("title"));
        Assert.Equal(Id(folder), created.Str("folderId"));
    }

    [Theory(DisplayName = "BB-F2-03 非 .drawio 后缀的文件被拒绝")]
    [InlineData("流程.txt")]
    [InlineData("流程.png")]
    [InlineData("流程.xml")]
    [InlineData("没有后缀")]
    public async Task F2_03_WrongExtension_Rejected(string fileName)
    {
        var owner = await NewUserAsync();
        await ImportAsync(owner, DrawioFile(Utf8(DrawioSamples.Diagram("a")), fileName)).ShouldFail(BadRequest, "VALIDATION_ERROR");
        Assert.Empty(await ListDiagramsAsync(owner));
    }

    [Fact(DisplayName = "BB-F2-04 超过 5 MB 的文件被拒绝")]
    public async Task F2_04_TooLarge_Rejected()
    {
        var owner = await NewUserAsync();
        var bytes = Utf8(DrawioSamples.OfExactUtf8Size(5 * 1024 * 1024 + 1));

        await ImportAsync(owner, DrawioFile(bytes, "超大.drawio")).ShouldFail(PayloadTooLarge, "PAYLOAD_TOO_LARGE");
        Assert.Empty(await ListDiagramsAsync(owner));
    }

    [Fact(DisplayName = "BB-F2-05 非 UTF-8 编码的二进制文件被拒绝")]
    public async Task F2_05_NonUtf8_Rejected()
    {
        var owner = await NewUserAsync();
        var bytes = new byte[] { 0xFF, 0xFE, 0xC3, 0x28, 0xA0, 0xA1, 0xE2, 0x28, 0xA1, 0x00, 0x80 };

        await ImportAsync(owner, DrawioFile(bytes, "乱码.drawio")).ShouldFail(BadRequest, "VALIDATION_ERROR");
    }

    [Fact(DisplayName = "BB-F2-06 空文件或未选择文件时被拒绝")]
    public async Task F2_06_EmptyOrMissingFile_Rejected()
    {
        var owner = await NewUserAsync();
        await ImportAsync(owner, DrawioFile(Array.Empty<byte>(), "空文件.drawio")).ShouldFail(BadRequest, "VALIDATION_ERROR");

        var noFile = new MultipartFormDataContent { { new StringContent("只有标题", Encoding.UTF8), "title" } };
        await ImportAsync(owner, noFile).ShouldFail(BadRequest, "VALIDATION_ERROR");
    }
}
