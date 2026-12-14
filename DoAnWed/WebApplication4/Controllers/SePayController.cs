using System;
using System.IO;
using System.Text;
using System.Web.Mvc;
using System.Web.Script.Serialization;
using System.Web.SessionState;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    [SessionState(SessionStateBehavior.Disabled)]
    public class SePayController : Controller
    {
        [HttpGet]
        public ActionResult Index()
        {
            return Content("SePay Controller is running!");
        }

        [HttpPost]
        public ActionResult Webhook()
        {
            if (!SePayService.IsConfigured) return new HttpStatusCodeResult(503);
            if (!SePayService.IsAuthorized(Request.Headers["Authorization"]))
                return new HttpStatusCodeResult(401);

            if (!string.Equals(Request.ContentType.Split(';')[0].Trim(), "application/json",
                StringComparison.OrdinalIgnoreCase)) return new HttpStatusCodeResult(415);

            const int maxBody = 16384;
            var buffer = new char[maxBody + 1];
            SePayWebhookModel data;
            try
            {
                using (var reader = new StreamReader(Request.InputStream, Encoding.UTF8, true, 1024, true))
                {
                    int length = reader.ReadBlock(buffer, 0, buffer.Length);
                    if (length > maxBody) return new HttpStatusCodeResult(413);
                    data = new JavaScriptSerializer { MaxJsonLength = maxBody, RecursionLimit = 8 }
                        .Deserialize<SePayWebhookModel>(new string(buffer, 0, length));
                }
            }
            catch (ArgumentException) { return new HttpStatusCodeResult(400); }
            catch (InvalidOperationException) { return new HttpStatusCodeResult(400); }
            catch (FormatException) { return new HttpStatusCodeResult(400); }
            catch (OverflowException) { return new HttpStatusCodeResult(400); }

            if (data == null || data.id <= 0) return new HttpStatusCodeResult(400);

            try
            {
                SePayService.ProcessWebhook(data);
                return Json(new { success = true });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("SePay webhook #{0}: {1}", data.id, ex.GetType().Name);
                return new HttpStatusCodeResult(503);
            }
        }
    }
}
