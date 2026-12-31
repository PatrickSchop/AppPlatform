using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using PS.AppPlatform.Endpoints;

namespace PS.AppPlatform.Generated;

public class SignalFunctions(ISignalEndpoints inner)
{
    [Function("GetSignals")]
    [Authorize]
    public Task<IActionResult> Wait(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/signals/wait")] HttpRequest req)
        => inner.WaitAsync(req, req.HttpContext.RequestAborted);

    [Function("GetAnonymousSignals")]
    // Anonymous because it serves only resource topics that opt in, and the app's resolver admits each request.
    [AllowAnonymous]
    public Task<IActionResult> WaitAnonymous(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/signals/anonymous/wait")] HttpRequest req)
        => inner.WaitAnonymousAsync(req, req.HttpContext.RequestAborted);
}
