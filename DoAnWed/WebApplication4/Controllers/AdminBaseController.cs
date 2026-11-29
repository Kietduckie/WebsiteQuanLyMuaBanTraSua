using System;
using System.Web.Mvc;
using WebApplication4.Models;

namespace WebApplication4.Controllers
{
    public abstract class AdminBaseController : Controller
    {
        protected readonly QuanLyMuaBanTraSuaEntities db = new QuanLyMuaBanTraSuaEntities();

        protected bool IsAdminSession()
        {
            return Session != null
                && Session["UserRole"] != null
                && string.Equals(Session["UserRole"].ToString(), "admin", StringComparison.OrdinalIgnoreCase);
        }

        protected override void OnAuthorization(AuthorizationContext filterContext)
        {
            if (!IsAdminSession())
            {
                TempData["Error"] = "Bạn cần đăng nhập bằng tài khoản Quản trị viên (Admin) để truy cập trang này.";
                filterContext.Result = RedirectToAction("DangNhap", "NguoiDung");
                return;
            }
            base.OnAuthorization(filterContext);
        }

        protected override void OnActionExecuting(ActionExecutingContext filterContext)
        {
            if (!IsAdminSession())
            {
                TempData["Error"] = "Bạn cần đăng nhập bằng tài khoản Quản trị viên (Admin) để truy cập trang này.";
                filterContext.Result = RedirectToAction("DangNhap", "NguoiDung");
                return;
            }
            base.OnActionExecuting(filterContext);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                db.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
