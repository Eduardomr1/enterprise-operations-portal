using Microsoft.JSInterop;

namespace OpsCore.Web.Services;

public sealed class FileDownloadService(IJSRuntime jsRuntime)
{
    public async Task DownloadBytesAsync(string fileName, string contentType, byte[] data)
    {
        var base64 = Convert.ToBase64String(data);
        await jsRuntime.InvokeVoidAsync("opsCorePortal.downloadFile", fileName, contentType, base64);
    }
}
