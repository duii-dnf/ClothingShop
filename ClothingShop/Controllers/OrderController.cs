using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;
using ClothingShop.Models;
using ClothingShop.Services;
using ClothingShop.Web.Services;
using ClothingShop.Web.ViewModels;

namespace ClothingShop.Controllers
{
    public class OrderController : Controller
    {
        private CartService _cartService = new CartService();
        private ClothingShopDBEntities db = new ClothingShopDBEntities();

        public ActionResult Checkout()
        {
            var currentUser = SessionHelper.GetCurrentUser(Session);
            if (currentUser == null)
                return RedirectToAction("Login", "Account", new { returnUrl = Url.Action("Checkout", "Order") });

            var cart = _cartService.GetCart();
            if (cart == null || cart.Count == 0)
                return RedirectToAction("Index", "Cart");

            PopulateCheckoutViewBag(cart);

            var savedAddresses = db.UserAddresses
                .Where(a => a.UserId == currentUser.UserId)
                .OrderByDescending(a => a.IsDefault)
                .ThenByDescending(a => a.CreatedAt)
                .ToList();

            var defaultAddr = savedAddresses.FirstOrDefault(a => a.IsDefault) ?? savedAddresses.FirstOrDefault();

            var model = new CheckoutVM
            {
                SavedAddresses = savedAddresses,
                SelectedAddressId = defaultAddr?.AddressId,
                ReceiverName = defaultAddr?.ReceiverName ?? currentUser.FullName,
                Phone = defaultAddr?.ReceiverPhone ?? currentUser.Phone,
                Province = defaultAddr?.Province,
                District = defaultAddr?.District,
                Ward = defaultAddr?.Ward,
                Address = defaultAddr?.DetailAddress ?? currentUser.Address ?? "",
                Note = defaultAddr?.Notes ?? ""
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Checkout(CheckoutVM model)
        {
            var currentUser = SessionHelper.GetCurrentUser(Session);
            if (currentUser == null)
                return RedirectToAction("Login", "Account", new { returnUrl = Url.Action("Checkout", "Order") });

            var cart = _cartService.GetCart();
            if (cart == null || cart.Count == 0)
                return RedirectToAction("Index", "Cart");

            if (model.SelectedAddressId.HasValue && model.SelectedAddressId.Value > 0)
            {
                var addr = db.UserAddresses.FirstOrDefault(a => a.AddressId == model.SelectedAddressId.Value && a.UserId == currentUser.UserId);
                if (addr != null)
                {
                    model.ReceiverName = addr.ReceiverName;
                    model.Phone = addr.ReceiverPhone;
                    model.Province = addr.Province;
                    model.District = addr.District;
                    model.Ward = addr.Ward;
                    model.Address = addr.DetailAddress;
                    ModelState.Remove("ReceiverName");
                    ModelState.Remove("Phone");
                    ModelState.Remove("Province");
                    ModelState.Remove("District");
                    ModelState.Remove("Ward");
                    ModelState.Remove("Address");
                }
            }
            else
            {
                model.ReceiverName = (model.ReceiverName ?? "").Trim();
                model.Phone = (model.Phone ?? "").Trim();
                model.Province = (model.Province ?? "").Trim();
                model.District = (model.District ?? "").Trim();
                model.Ward = (model.Ward ?? "").Trim();
                model.Address = (model.Address ?? "").Trim();
            }

            if (model.PaymentMethod != PaymentMethods.COD && model.PaymentMethod != PaymentMethods.BankTransfer)
            {
                ModelState.AddModelError("PaymentMethod", "Vui lòng chọn phương thức thanh toán.");
            }

            // Kiểm tra tồn kho & đồng bộ giá bán trực tiếp từ Pricing Engine
            decimal subtotal = 0m;
            decimal couponEligibleSubtotal = 0m;

            foreach (var item in cart)
            {
                ProductVariant variant = null;
                var prod = db.Products.Find(item.ProductId);

                if (item.ProductVariantId.HasValue)
                {
                    variant = db.ProductVariants.Find(item.ProductVariantId.Value);
                    if (variant == null || !variant.IsActive || variant.Stock < item.Quantity)
                        ModelState.AddModelError("", $"Sản phẩm '{item.ProductName}' ({item.Size} - {item.Color}) không đủ tồn kho.");
                }
                else
                {
                    if (prod == null || !prod.IsActive || prod.Stock < item.Quantity)
                        ModelState.AddModelError("", $"Sản phẩm '{item.ProductName}' không đủ tồn kho.");
                }

                if (prod != null)
                {
                    var priceInfo = PricingService.ResolvePrice(db, prod, variant);
                    item.UnitPrice = priceInfo.FinalPrice;
                    decimal lineAmount = item.UnitPrice * item.Quantity;
                    subtotal += lineAmount;

                    if (priceInfo.AllowWithCoupon)
                        couponEligibleSubtotal += lineAmount;
                }
                else
                {
                    subtotal += item.UnitPrice * item.Quantity;
                    couponEligibleSubtotal += item.UnitPrice * item.Quantity;
                }
            }

            // Kiểm tra mã khuyến mãi (tối đa 1 mã/đơn, tôn trọng AllowWithCoupon và mức trần MaxDiscount)
            decimal shippingFee = subtotal >= 500000m || subtotal == 0 ? 0m : 30000m;
            decimal discountAmount = 0m;
            Coupon validCoupon = null;

            if (!string.IsNullOrWhiteSpace(model.CouponCode))
            {
                string code = model.CouponCode.Trim().ToUpper();
                var today = DateTime.Today;
                var coupon = db.Coupons.FirstOrDefault(c => c.Code == code && c.IsActive);
                if (coupon == null)
                    ModelState.AddModelError("CouponCode", "Mã giảm giá không tồn tại hoặc đã bị khóa.");
                else if (today < coupon.StartDate.Date || today > coupon.EndDate.Date)
                    ModelState.AddModelError("CouponCode", "Mã giảm giá chưa đến hạn hoặc đã hết hạn.");
                else if (coupon.UsedCount >= coupon.UsageLimit)
                    ModelState.AddModelError("CouponCode", "Mã giảm giá đã hết lượt sử dụng.");
                else if (couponEligibleSubtotal <= 0)
                    ModelState.AddModelError("CouponCode", "Các sản phẩm khuyến mãi trong giỏ không hỗ trợ áp dụng kèm mã giảm giá.");
                else if (couponEligibleSubtotal < coupon.MinOrder)
                    ModelState.AddModelError("CouponCode", $"Tổng tiền sản phẩm đủ điều kiện phải đạt tối thiểu {PriceFormatter.Vnd(coupon.MinOrder)} để dùng mã này.");
                else
                {
                    validCoupon = coupon;
                    decimal discount = Math.Round(couponEligibleSubtotal * coupon.DiscountPercent / 100m, 0);
                    if (coupon.MaxDiscount.HasValue && coupon.MaxDiscount.Value > 0 && discount > coupon.MaxDiscount.Value)
                    {
                        discount = coupon.MaxDiscount.Value;
                    }
                    discountAmount = discount;
                }
            }

            if (!ModelState.IsValid)
            {
                PopulateCheckoutViewBag(cart);
                model.SavedAddresses = db.UserAddresses.Where(a => a.UserId == currentUser.UserId).ToList();
                return View(model);
            }

            using (var tx = db.Database.BeginTransaction())
            {
                try
                {
                    decimal totalAmount = Math.Max(0m, subtotal + shippingFee - discountAmount);
                    bool isOnline = model.PaymentMethod == PaymentMethods.BankTransfer || model.PaymentMethod == "Online";

                    var fullAddress = string.Join(", ", new[] { model.Address, model.Ward, model.District, model.Province }
                        .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()));

                    var order = new Order
                    {
                        UserId = currentUser.UserId,
                        OrderDate = DateTime.Now,
                        PaymentDate = isOnline ? (DateTime?)DateTime.Now : null,
                        PaymentStatus = isOnline ? "Paid" : "Unpaid",
                        ReceiverName = model.ReceiverName.Trim(),
                        Phone = model.Phone.Trim(),
                        Address = fullAddress,
                        PaymentMethod = model.PaymentMethod ?? PaymentMethods.COD,
                        Status = OrderStatus.Pending,
                        Note = model.Note,
                        CouponId = validCoupon?.CouponId,
                        Subtotal = subtotal,
                        ShippingFee = shippingFee,
                        DiscountAmount = discountAmount,
                        TotalAmount = totalAmount
                    };

                    db.Orders.Add(order);
                    db.SaveChanges();

                    if (validCoupon != null)
                        validCoupon.UsedCount += 1;

                    foreach (var item in cart)
                    {
                        db.OrderDetails.Add(new OrderDetail
                        {
                            OrderId = order.OrderId,
                            ProductId = item.ProductId,
                            ProductVariantId = item.ProductVariantId,
                            Size = item.Size,
                            Color = item.Color,
                            Quantity = item.Quantity,
                            UnitPrice = item.UnitPrice
                        });

                        // Trừ suất khuyến mãi theo sản phẩm (nếu đang nằm trong chiến dịch Sale)
                        PricingService.ConsumePromoSlot(db, item.ProductId, item.Quantity);

                        if (item.ProductVariantId.HasValue)
                        {
                            var v = db.ProductVariants.Find(item.ProductVariantId.Value);
                            if (v != null)
                            {
                                v.Stock = Math.Max(0, v.Stock - item.Quantity);
                                db.InventoryLogs.Add(new InventoryLog
                                {
                                    ProductId = item.ProductId,
                                    VariantId = v.VariantId,
                                    ChangeType = "OrderPlaced",
                                    QuantityChange = -item.Quantity,
                                    StockAfter = v.Stock,
                                    ReferenceType = "Order",
                                    ReferenceId = order.OrderId,
                                    Note = $"Đặt hàng #{order.OrderId}",
                                    CreatedAt = DateTime.Now,
                                    CreatedBy = currentUser.FullName
                                });
                            }
                        }

                        var prod = db.Products.Find(item.ProductId);
                        if (prod != null)
                            prod.Stock = Math.Max(0, prod.Stock - item.Quantity);
                    }

                    if (model.SaveToAddressBook && (!model.SelectedAddressId.HasValue || model.SelectedAddressId.Value == 0))
                    {
                        db.UserAddresses.Add(new UserAddress
                        {
                            UserId = currentUser.UserId,
                            ReceiverName = model.ReceiverName.Trim(),
                            ReceiverPhone = model.Phone.Trim(),
                            Province = model.Province,
                            District = model.District,
                            Ward = model.Ward,
                            DetailAddress = model.Address.Trim(),
                            Notes = model.Note,
                            IsDefault = !db.UserAddresses.Any(a => a.UserId == currentUser.UserId),
                            CreatedAt = DateTime.Now
                        });
                    }

                    db.SaveChanges();
                    tx.Commit();

                    _cartService.ClearCart();
                    Session[SessionHelper.CartCountKey] = 0;

                    TempData["Success"] = $"Đặt hàng thành công! Mã đơn hàng #{order.OrderId}.";
                    return RedirectToAction("Success", new { id = order.OrderId });
                }
                catch (Exception ex)
                {
                    tx.Rollback();
                    ModelState.AddModelError("", "Có lỗi khi đặt hàng: " + ex.Message);
                    PopulateCheckoutViewBag(cart);
                    model.SavedAddresses = db.UserAddresses.Where(a => a.UserId == currentUser.UserId).ToList();
                    return View(model);
                }
            }
        }

        public ActionResult Success(int id)
        {
            var currentUser = SessionHelper.GetCurrentUser(Session);
            if (currentUser == null)
                return RedirectToAction("Login", "Account");

            var order = db.Orders.FirstOrDefault(o => o.OrderId == id);
            if (order == null || (order.UserId != currentUser.UserId && !currentUser.CanAccessAdmin))
                return RedirectToAction("Index", "Home");

            ViewBag.OrderId = id;
            return View(order);
        }

        public ActionResult History()
        {
            var currentUser = SessionHelper.GetCurrentUser(Session);
            if (currentUser == null)
                return RedirectToAction("Login", "Account", new { returnUrl = Url.Action("History", "Order") });

            var orders = db.Orders
                .Include("OrderDetails.Product")
                .Where(o => o.UserId == currentUser.UserId)
                .OrderByDescending(o => o.OrderDate)
                .ToList();

            return View(orders);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Cancel(int orderId, string cancelReason, string otherReason = null, string refundInfo = null)
        {
            var currentUser = SessionHelper.GetCurrentUser(Session);
            if (currentUser == null)
                return RedirectToAction("Login", "Account");

            var order = db.Orders.FirstOrDefault(o => o.OrderId == orderId && o.UserId == currentUser.UserId);
            if (order == null)
            {
                TempData["Error"] = "Không tìm thấy đơn hàng.";
                return RedirectToAction("History");
            }

            if (!string.Equals(order.Status, OrderStatus.Pending, StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "Đơn hàng đã được xác nhận hoặc đang giao, không thể gửi yêu cầu hủy.";
                return RedirectToAction("History");
            }

            if (!string.IsNullOrEmpty(order.Note) && order.Note.Contains("[YÊU CẦU HỦY"))
            {
                TempData["Error"] = "Đơn hàng này đã gửi yêu cầu hủy và đang chờ cửa hàng xác nhận.";
                return RedirectToAction("History");
            }

            string finalReason = string.Equals(cancelReason, "Khác", StringComparison.OrdinalIgnoreCase)
                ? (otherReason ?? string.Empty).Trim()
                : (cancelReason ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(finalReason))
            {
                TempData["Error"] = "Vui lòng chọn hoặc nhập lý do hủy đơn hàng.";
                return RedirectToAction("History");
            }

            bool isPaid = string.Equals(order.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase);
            string cancelTag;

            if (isPaid)
            {
                string cleanRefund = (refundInfo ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(cleanRefund))
                {
                    TempData["Error"] = "Đơn hàng đã chuyển khoản cần cung cấp thông tin tài khoản nhận hoàn tiền.";
                    return RedirectToAction("History");
                }
                cancelTag = $"[YÊU CẦU HỦY - HOÀN TIỀN]: {finalReason} | TK hoàn tiền: {cleanRefund}";
            }
            else
            {
                cancelTag = $"[YÊU CẦU HỦY]: {finalReason}";
            }

            string combinedNote = string.IsNullOrWhiteSpace(order.Note)
                ? cancelTag
                : $"{order.Note.Trim()} | {cancelTag}";

            if (combinedNote.Length > 300)
                combinedNote = combinedNote.Substring(0, 300);

            order.Note = combinedNote;
            db.SaveChanges();

            TempData["Success"] = isPaid
                ? $"Đã gửi yêu cầu hủy & hoàn tiền cho đơn hàng #{order.OrderId}. Cửa hàng sẽ xác nhận và hoàn tiền trong 1–3 ngày làm việc."
                : $"Đã gửi yêu cầu hủy đơn hàng #{order.OrderId}. Vui lòng chờ cửa hàng xác nhận.";

            return RedirectToAction("History");
        }

        private void PopulateCheckoutViewBag(List<CartItemVM> cart)
        {
            decimal couponEligibleSubtotal = 0m;

            foreach (var item in cart)
            {
                var prod = db.Products.Find(item.ProductId);
                var variant = item.ProductVariantId.HasValue ? db.ProductVariants.Find(item.ProductVariantId.Value) : null;
                if (prod != null)
                {
                    var priceInfo = PricingService.ResolvePrice(db, prod, variant);
                    item.UnitPrice = priceInfo.FinalPrice;
                    if (priceInfo.AllowWithCoupon)
                    {
                        couponEligibleSubtotal += item.UnitPrice * item.Quantity;
                    }
                }
                else
                {
                    couponEligibleSubtotal += item.UnitPrice * item.Quantity;
                }
            }

            decimal subtotal = _cartService.GetCartTotal();
            decimal shippingFee = subtotal >= 500000m || subtotal == 0 ? 0m : 30000m;
            ViewBag.CartItems = cart;
            ViewBag.SubTotal = subtotal;
            ViewBag.CouponEligibleSubtotal = couponEligibleSubtotal;
            ViewBag.ShippingFee = shippingFee;
            ViewBag.Total = subtotal + shippingFee;

            DateTime today = DateTime.Today;
            ViewBag.Coupons = db.Coupons
                .Where(c => c.IsActive && c.StartDate <= today && c.EndDate >= today && c.UsedCount < c.UsageLimit)
                .ToList();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}