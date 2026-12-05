using System;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using ClothingShop.Filters;
using ClothingShop.Models;

namespace ClothingShop.Areas.Admin.Controllers
{
    [AdminAuthorize(Roles = AppRoles.Admin)]
    public class CouponController : AdminBaseController
    {
        private readonly ClothingShopDBEntities db = new ClothingShopDBEntities();

        // Trạng thái logic của mã khuyến mãi
        private string GetCouponState(Coupon c, DateTime today)
        {
            if (!c.IsActive) return "stopped";
            if (today > c.EndDate.Date) return "expired";
            if (c.UsageLimit > 0 && c.UsedCount >= c.UsageLimit) return "exhausted";
            if (today < c.StartDate.Date) return "upcoming";
            return "running";
        }

        private bool IsEndedState(string state)
        {
            return state == "stopped" || state == "expired" || state == "exhausted";
        }

        // GET: Admin/Coupon (Có lọc + phân trang 10 mã/trang)
        public ActionResult Index(string keyword, string status, int page = 1)
        {
            const int pageSize = 10;
            if (page < 1) page = 1;
            DateTime today = DateTime.Today;

            var allCoupons = db.Coupons.ToList();
            ViewBag.TotalCountAll = allCoupons.Count;
            ViewBag.RunningCount = allCoupons.Count(c => GetCouponState(c, today) == "running");
            ViewBag.UpcomingCount = allCoupons.Count(c => GetCouponState(c, today) == "upcoming");
            ViewBag.EndedCount = allCoupons.Count(c => IsEndedState(GetCouponState(c, today)));

            var filtered = allCoupons.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim().ToLower();
                filtered = filtered.Where(c =>
                    (c.Code != null && c.Code.ToLower().Contains(kw)) ||
                    (c.Note != null && c.Note.ToLower().Contains(kw)));
                ViewBag.Keyword = keyword.Trim();
            }

            if (status == "running")
                filtered = filtered.Where(c => GetCouponState(c, today) == "running");
            else if (status == "upcoming")
                filtered = filtered.Where(c => GetCouponState(c, today) == "upcoming");
            else if (status == "ended")
                filtered = filtered.Where(c => IsEndedState(GetCouponState(c, today)));

            var ordered = filtered
                .OrderByDescending(c => GetCouponState(c, today) == "running")
                .ThenByDescending(c => GetCouponState(c, today) == "upcoming")
                .ThenByDescending(c => c.CouponId)
                .ToList();

            int totalCount = ordered.Count;
            int totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
            if (totalPages < 1) totalPages = 1;
            if (page > totalPages) page = totalPages;

            ViewBag.Status = status;
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            ViewBag.TotalCount = totalCount;
            ViewBag.PageSize = pageSize;

            var pagedList = ordered
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return View(pagedList);
        }

        // GET: Admin/Coupon/Create (Hỗ trợ Nhân bản từ mã cũ qua duplicateFromId)
        public ActionResult Create(int? duplicateFromId = null)
        {
            var model = new Coupon
            {
                DiscountPercent = 10,
                MaxDiscount = 50000,
                MinOrder = 150000,
                UsageLimit = 100,
                StartDate = DateTime.Today,
                EndDate = DateTime.Today.AddDays(7),
                IsActive = true
            };

            if (duplicateFromId.HasValue)
            {
                var source = db.Coupons.Find(duplicateFromId.Value);
                if (source != null)
                {
                    model.Code = source.Code + "_NEW";
                    model.DiscountPercent = source.DiscountPercent;
                    model.MaxDiscount = source.MaxDiscount ?? 100000;
                    model.MinOrder = source.MinOrder;
                    model.UsageLimit = source.UsageLimit;
                    model.Note = source.Note;
                    model.StartDate = DateTime.Today;
                    model.EndDate = DateTime.Today.AddDays(7);
                    model.IsActive = true;
                    ViewBag.DuplicatedFrom = source.Code;
                }
            }

            return View(model);
        }

        // POST: Admin/Coupon/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create([Bind(Include = "Code,DiscountPercent,MaxDiscount,MinOrder,UsageLimit,StartDate,EndDate,Note,IsActive")] Coupon coupon)
        {
            ValidateCouponCore(coupon, isEdit: false);

            if (ModelState.IsValid)
            {
                coupon.Code = coupon.Code.Trim().ToUpper();
                coupon.Note = string.IsNullOrWhiteSpace(coupon.Note) ? null : coupon.Note.Trim();
                coupon.UsedCount = 0;

                db.Coupons.Add(coupon);
                db.SaveChanges();

                TempData["Success"] = $"Đã tạo mã khuyến mãi \"{coupon.Code}\" thành công.";
                return RedirectToAction("Index");
            }

            return View(coupon);
        }

        // GET: Admin/Coupon/Edit/5
        public ActionResult Edit(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            var coupon = db.Coupons.Find(id);
            if (coupon == null) return HttpNotFound();

            string state = GetCouponState(coupon, DateTime.Today);
            if (IsEndedState(state))
            {
                TempData["Error"] = $"Mã \"{coupon.Code}\" đã kết thúc nên không thể chỉnh sửa. Hãy dùng nút Nhân bản để tạo đợt mới.";
                return RedirectToAction("Index");
            }

            // Chỉ mở toàn bộ khi chưa chạy và chưa có lượt dùng; đang chạy chỉ mở Số lượng, Ngày kết thúc, Ghi chú
            ViewBag.IsRunningMode = (state == "running" || coupon.UsedCount > 0);
            return View(coupon);
        }

        // POST: Admin/Coupon/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit([Bind(Include = "CouponId,Code,DiscountPercent,MaxDiscount,MinOrder,UsageLimit,StartDate,EndDate,Note,IsActive")] Coupon coupon)
        {
            var existing = db.Coupons.Find(coupon.CouponId);
            if (existing == null) return HttpNotFound();

            string state = GetCouponState(existing, DateTime.Today);
            if (IsEndedState(state))
            {
                TempData["Error"] = $"Mã \"{existing.Code}\" đã kết thúc, không thể chỉnh sửa.";
                return RedirectToAction("Index");
            }

            bool isRunningMode = (state == "running" || existing.UsedCount > 0);
            ViewBag.IsRunningMode = isRunningMode;

            if (isRunningMode)
            {
                // ĐANG CHẠY: Chỉ cho sửa Số lượng (UsageLimit), Ngày kết thúc (EndDate), Ghi chú (Note)
                ModelState.Clear();

                if (coupon.UsageLimit < existing.UsedCount || coupon.UsageLimit < 1)
                    ModelState.AddModelError("UsageLimit", $"Giới hạn lượt dùng phải lớn hơn hoặc bằng số lượt đã dùng ({existing.UsedCount}).");

                if (coupon.EndDate.Date < existing.StartDate.Date)
                    ModelState.AddModelError("EndDate", "Ngày kết thúc phải lớn hơn hoặc bằng ngày bắt đầu.");

                if (coupon.EndDate.Date < DateTime.Today)
                    ModelState.AddModelError("EndDate", "Ngày kết thúc không được nhỏ hơn hôm nay.");

                if (ModelState.IsValid)
                {
                    existing.UsageLimit = coupon.UsageLimit;
                    existing.EndDate = coupon.EndDate.Date;
                    existing.Note = string.IsNullOrWhiteSpace(coupon.Note) ? null : coupon.Note.Trim();
                    db.SaveChanges();

                    TempData["Success"] = $"Đã cập nhật giới hạn / thời hạn cho mã đang chạy \"{existing.Code}\".";
                    return RedirectToAction("Index");
                }

                // Giữ nguyên các trường bị khóa khi trả lại View có lỗi
                coupon.Code = existing.Code;
                coupon.DiscountPercent = existing.DiscountPercent;
                coupon.MaxDiscount = existing.MaxDiscount;
                coupon.MinOrder = existing.MinOrder;
                coupon.StartDate = existing.StartDate;
                coupon.UsedCount = existing.UsedCount;
                coupon.IsActive = existing.IsActive;
                return View(coupon);
            }
            else
            {
                // CHƯA CHẠY: Cho sửa toàn bộ
                ValidateCouponCore(coupon, isEdit: true);

                if (ModelState.IsValid)
                {
                    existing.Code = coupon.Code.Trim().ToUpper();
                    existing.DiscountPercent = coupon.DiscountPercent;
                    existing.MaxDiscount = coupon.MaxDiscount;
                    existing.MinOrder = coupon.MinOrder;
                    existing.UsageLimit = coupon.UsageLimit;
                    existing.StartDate = coupon.StartDate.Date;
                    existing.EndDate = coupon.EndDate.Date;
                    existing.Note = string.IsNullOrWhiteSpace(coupon.Note) ? null : coupon.Note.Trim();
                    existing.IsActive = coupon.IsActive;

                    db.SaveChanges();
                    TempData["Success"] = $"Đã cập nhật toàn bộ thông tin mã \"{existing.Code}\".";
                    return RedirectToAction("Index");
                }

                coupon.UsedCount = existing.UsedCount;
                return View(coupon);
            }
        }

        // POST: Admin/Coupon/StopEarly/5 (Ngừng áp dụng / Kết thúc sớm cho mã đã có lượt dùng)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult StopEarly(int id)
        {
            var coupon = db.Coupons.Find(id);
            if (coupon == null) return HttpNotFound();

            if (!coupon.IsActive)
            {
                TempData["Error"] = $"Mã \"{coupon.Code}\" đã ngừng áp dụng trước đó.";
                return RedirectToAction("Index");
            }

            coupon.IsActive = false;
            db.SaveChanges();

            TempData["Success"] = $"Đã ngừng áp dụng (kết thúc sớm) mã \"{coupon.Code}\". Lịch sử {coupon.UsedCount} lượt đã dùng vẫn được giữ nguyên.";
            return RedirectToAction("Index");
        }

        // GET: Admin/Coupon/Delete/5 (Chỉ cho xóa nếu chưa có lượt dùng nào)
        public ActionResult Delete(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            var coupon = db.Coupons.Find(id);
            if (coupon == null) return HttpNotFound();

            bool hasUsed = coupon.UsedCount > 0 || db.Orders.Any(o => o.CouponId == id);
            if (hasUsed)
            {
                TempData["Error"] = $"Mã \"{coupon.Code}\" đã phát sinh lượt sử dụng nên không thể xóa. Hãy dùng nút 'Ngừng áp dụng'.";
                return RedirectToAction("Index");
            }

            return View(coupon);
        }

        // POST: Admin/Coupon/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public ActionResult DeleteConfirmed(int id)
        {
            var coupon = db.Coupons.Find(id);
            if (coupon == null) return HttpNotFound();

            bool hasUsed = coupon.UsedCount > 0 || db.Orders.Any(o => o.CouponId == id);
            if (hasUsed)
            {
                TempData["Error"] = $"Không thể xóa mã \"{coupon.Code}\" vì đã có đơn hàng sử dụng. Hãy dùng 'Ngừng áp dụng'.";
                return RedirectToAction("Index");
            }

            db.Coupons.Remove(coupon);
            db.SaveChanges();
            TempData["Success"] = $"Đã xóa vĩnh viễn mã khuyến mãi \"{coupon.Code}\" (0 lượt dùng).";
            return RedirectToAction("Index");
        }

        private void ValidateCouponCore(Coupon coupon, bool isEdit)
        {
            if (string.IsNullOrWhiteSpace(coupon.Code))
            {
                ModelState.AddModelError("Code", "Vui lòng nhập mã khuyến mãi.");
            }
            else
            {
                string cleanCode = coupon.Code.Trim().ToUpper();
                bool dup = isEdit
                    ? db.Coupons.Any(c => c.CouponId != coupon.CouponId && c.Code.ToUpper() == cleanCode)
                    : db.Coupons.Any(c => c.Code.ToUpper() == cleanCode);

                if (dup)
                    ModelState.AddModelError("Code", $"Mã khuyến mãi \"{cleanCode}\" đã tồn tại.");
            }

            if (coupon.DiscountPercent < 1 || coupon.DiscountPercent > 100)
                ModelState.AddModelError("DiscountPercent", "Phần trăm giảm phải từ 1% đến 100%.");

            // Nguyên tắc chốt chặn: Giảm theo % bắt buộc phải có mức trần tối đa
            if (!coupon.MaxDiscount.HasValue || coupon.MaxDiscount.Value < 1000)
                ModelState.AddModelError("MaxDiscount", "Giảm theo % bắt buộc phải cài mức giảm tối đa (trần) từ 1.000₫ trở lên để tránh lỗ đơn lớn.");

            if (coupon.MinOrder < 0)
                ModelState.AddModelError("MinOrder", "Đơn hàng tối thiểu không được âm.");

            if (coupon.UsageLimit < 1)
                ModelState.AddModelError("UsageLimit", "Giới hạn lượt dùng phải lớn hơn 0.");

            if (coupon.StartDate.Date < DateTime.Today)
                ModelState.AddModelError("StartDate", "Ngày bắt đầu không được nằm trong quá khứ.");

            if (coupon.EndDate.Date < coupon.StartDate.Date)
                ModelState.AddModelError("EndDate", "Ngày kết thúc phải lớn hơn hoặc bằng ngày bắt đầu.");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}