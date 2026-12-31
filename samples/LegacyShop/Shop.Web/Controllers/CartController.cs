using System.Web.Mvc;

namespace Shop.Web.Controllers
{
    public class CartController : Controller
    {
        public ActionResult Index() => View(System.Web.HttpContext.Current.Session["cart"]);
    }
}
