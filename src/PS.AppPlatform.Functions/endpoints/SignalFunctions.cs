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
}
