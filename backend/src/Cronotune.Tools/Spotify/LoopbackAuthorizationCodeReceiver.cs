using System.Net;
using System.Text;

namespace Cronotune.Tools.Spotify;

// Listens on the loopback redirect URI for the single request the browser makes after sign-in.
public sealed class LoopbackAuthorizationCodeReceiver(Uri redirectUri, TextWriter output) : IAuthorizationCodeReceiver
{
    public async Task<AuthorizationCallback> ReceiveAsync(Uri authorizeUrl, CancellationToken cancellationToken)
    {
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirectUri.GetLeftPart(UriPartial.Authority) + "/");
        listener.Start();
        await using var stopOnCancel = cancellationToken.Register(listener.Stop);

        await output.WriteLineAsync($"Open this link and sign in to Spotify:{Environment.NewLine}  {authorizeUrl.AbsoluteUri}"); // AbsoluteUri keeps the escaping ToString() undoes

        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (context.Request.Url?.AbsolutePath != redirectUri.AbsolutePath)
            {
                context.Response.StatusCode = (int)HttpStatusCode.NotFound; // e.g. the browser asking for a favicon
                context.Response.Close();
                continue;
            }

            var query = context.Request.QueryString;
            var callback = new AuthorizationCallback(query["code"], query["state"], query["error"]);
            var reply = Encoding.UTF8.GetBytes("Spotify answered. You can close this tab and go back to the terminal.");
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.OutputStream.WriteAsync(reply, cancellationToken);
            context.Response.Close();
            return callback;
        }
    }
}
