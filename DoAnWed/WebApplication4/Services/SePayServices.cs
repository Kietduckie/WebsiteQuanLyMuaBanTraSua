using System;
using System.Configuration;
using System.Globalization;
using System.Linq;
using System.Net;
using System.IO;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WebApplication4.Helpers;
using WebApplication4.Models;

namespace WebApplication4.Services
{
    public static class SePayService
    {
        // Dùng các trạng thái đơn hiện có; ghi chứng từ vào lịch sử với tiền tố dành riêng.
        public const string JournalPrefix = "[SEPAY]|";
        public const string ReviewMessage = "Giao dịch đang được xác minh. Vui lòng không chuyển khoản lại để tránh phát sinh giao dịch trùng lặp";
        internal const string CheckoutPrefix = JournalPrefix + "ORDER|";
        internal const string ReviewPrefix = JournalPrefix + "REVIEW|";
        internal const string ClosePrefix = JournalPrefix + "CLOSE|";
        internal const string CreditPrefix = JournalPrefix + "IN|";
        private const string AppliedPrefix = JournalPrefix + "APPLY|";
        private const string RefundStartedPrefix = JournalPrefix + "REFUND-START|";
        private const string RefundPrefix = JournalPrefix + "REFUND|";
        private const string VerifiedRefundPrefix = JournalPrefix + "REFUND-VERIFIED|";
        private const string VerifiedOutPrefix = JournalPrefix + "OUT-ID|";
        private const string PopupPrefix = JournalPrefix + "POPUP|";
        internal const string ReviewSuffix = "|review";
        public const string RefundReviewStatus = "refund_review";

        private static readonly Regex OrderCode = new Regex(
            @"(?<![A-Z0-9])DH([1-9][0-9]{0,9})X[A-F0-9]{12}(?![A-Z0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string BankCode => Setting("SePayBankCode");
        public static string AccountNumber => Setting("SePayAccountNumber");
        public static string AccountName => Setting("SePayAccountName");
        private static string ApiKey => Setting("SePayWebhookApiKey");

        public static bool IsConfigured =>
            Regex.IsMatch(AccountNumber, @"\A[A-Za-z0-9]{1,34}\z") &&
            NormalizeBank(BankCode).Length > 0 && !string.IsNullOrWhiteSpace(ApiKey) &&
            ApiKey != "THAY_API_KEY_CUA_BAN" && ApiKey != "API_KEY_CUA_BAN" &&
            ApiKey != "DAN_API_KEY_VAO_DAY";

        private static string Setting(string key)
        {
            return (ConfigurationManager.AppSettings[key] ??
                    Environment.GetEnvironmentVariable(key) ?? "").Trim();
        }

        internal static bool IsAuthorized(string authorization)
        {
            if (!IsConfigured || authorization == null ||
                !authorization.StartsWith("Apikey ", StringComparison.OrdinalIgnoreCase))
                return false;

            string expected = ApiKey;
            string supplied = authorization.Substring("Apikey ".Length);
            int difference = expected.Length ^ supplied.Length;
            for (int i = 0; i < expected.Length; i++)
                difference |= expected[i] ^ (i < supplied.Length ? supplied[i] : 0);

            return difference == 0;
        }

        public static bool IsVndAmount(decimal amount)
        {
            return amount > 0 && amount <= 9999999999m && amount == decimal.Truncate(amount);
        }

        public static string GenerateQRUrl(orders order, string transferContent)
        {
            return "https://vietqr.app/img?template=qronly&acc=" + Uri.EscapeDataString(AccountNumber) +
                "&bank=" + Uri.EscapeDataString(BankCode) + "&amount=" +
                order.total.ToString("0", CultureInfo.InvariantCulture) + "&des=" +
                Uri.EscapeDataString(transferContent);
        }

        internal static string CheckoutKey(Guid key) => CheckoutPrefix + key.ToString("N") + "|";

        internal static void RecordCheckout(QuanLyMuaBanTraSuaEntities db, orders order, Guid key)
        {
            string code = OrderPaymentHelper.IsBankTransfer(order)
                ? "DH" + order.id.ToString(CultureInfo.InvariantCulture) + "X" +
                    Guid.NewGuid().ToString("N").Substring(0, 12).ToUpperInvariant()
                : "";
            AddHistory(db, order, order.user_id, CheckoutKey(key) + code);
        }

        internal static int? FindCheckout(QuanLyMuaBanTraSuaEntities db, int userId, Guid key)
        {
            string prefix = CheckoutKey(key);
            return db.order_status_histories
                .Where(h => h.note.StartsWith(prefix) && h.orders.user_id == userId)
                .Select(h => (int?)h.order_id).FirstOrDefault();
        }

        public static string GetTransferContent(orders order)
        {
            string note = order.order_status_histories.Where(h => HasPrefix(h, CheckoutPrefix))
                .OrderBy(h => h.id).Select(h => h.note).FirstOrDefault();
            return note == null ? "" : note.Split('|').Last();
        }

        public static string NormalizeReference(string value)
        {
            string reference = (value ?? "").Trim().ToUpperInvariant();
            return Regex.IsMatch(reference, @"\A[A-Z0-9][A-Z0-9 ._:/-]{0,79}\z") ? reference : null;
        }

        private static string NormalizeBank(string value)
        {
            string bank = Regex.Replace(value ?? "", "[^A-Za-z0-9]", "").ToUpperInvariant();
            // Mã tạo VietQR là MB, còn SePay gửi MBBank trong webhook.
            return bank == "MBBANK" ? "MB" : bank;
        }

        internal static void ProcessWebhook(SePayWebhookModel data)
        {
            string configuredGateway = Setting("SePayWebhookGateway");
            if (configuredGateway.Length == 0) configuredGateway = BankCode;
            string gateway = NormalizeBank(configuredGateway);
            if (!string.Equals(data.transferType, "in", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(data.accountNumber?.Trim(), AccountNumber, StringComparison.Ordinal) ||
                gateway.Length == 0 || !string.Equals(NormalizeBank(data.gateway), gateway, StringComparison.Ordinal))
                return;

            string reference = NormalizeReference(data.referenceCode);
            if (reference == null || !IsVndAmount(data.transferAmount)) return;

            var codes = OrderCode.Matches(data.content ?? "").Cast<Match>().ToList();
            if (codes.Count != 1 || !int.TryParse(codes[0].Groups[1].Value, out int orderId)) return;
            string code = codes[0].Value;
            if (!string.IsNullOrWhiteSpace(data.code) &&
                !string.Equals(data.code.Trim(), code, StringComparison.OrdinalIgnoreCase)) return;

            using (var db = new QuanLyMuaBanTraSuaEntities())
            using (var transaction = db.Database.BeginTransaction())
            {
                LockJournal(db);
                var order = OrderPaymentHelper.LockOrder(db, orderId);
                if (order == null || !OrderPaymentHelper.IsBankTransfer(order)) return;
                db.Entry(order).Collection(o => o.order_status_histories).Load();
                if (!string.Equals(GetTransferContent(order), code, StringComparison.OrdinalIgnoreCase) ||
                    CreditExists(db, data.id, reference)) return;

                // Sau khi ghi nhận giao dịch bất thường, đối soát từng chứng từ trước khi chốt đơn.
                bool apply = CanApply(order) && data.transferAmount == order.total &&
                    !GetCredits(order).Any(c => !c.Refunded);
                AddHistory(db, order, order.user_id,
                    CreditNote(data.id, reference, data.transferAmount, apply ? "auto" : "review"));
                if (apply)
                {
                    order.payment_status = "paid";
                    if (HasOpenReview(order)) AddHistory(db, order, order.user_id, ClosePrefix + "auto");
                }

                db.SaveChanges();
                transaction.Commit();
            }
        }

        internal static void LockJournal(QuanLyMuaBanTraSuaEntities db)
        {
            VoucherService.AcquireTransactionAppLock(db, "SePay_PaymentJournal");
        }

        private static bool CreditExists(QuanLyMuaBanTraSuaEntities db, long sePayId, string reference)
        {
            string idPrefix = CreditPrefix + sePayId.ToString(CultureInfo.InvariantCulture) + "|";
            string refSegment = "|REF:" + reference + "|";
            return db.order_status_histories.Any(h => h.note.StartsWith(CreditPrefix) &&
                ((sePayId > 0 && h.note.StartsWith(idPrefix)) || h.note.Contains(refSegment)));
        }

        private static string CreditNote(long id, string reference, decimal amount, string result)
        {
            return CreditPrefix + id.ToString(CultureInfo.InvariantCulture) + "|REF:" + reference + "|" +
                amount.ToString("0", CultureInfo.InvariantCulture) + "|" + result;
        }

        internal static bool RegisterCredit(QuanLyMuaBanTraSuaEntities db, orders order, int adminId,
            string reference, decimal amount)
        {
            if (CreditExists(db, 0, reference)) return false;
            AddHistory(db, order, adminId, CreditNote(0, reference, amount, "review"));
            return true;
        }

        public static bool CanApply(orders order)
        {
            string status = (order.status ?? "").Trim().ToLowerInvariant();
            return OrderPaymentHelper.PaymentStatus(order) == "unpaid" &&
                (status == "new" || status == "processing" || status == "shipping" || status == "completed");
        }

        internal static bool ApplyCredit(QuanLyMuaBanTraSuaEntities db, orders order, int adminId, int creditId)
        {
            var credits = GetCredits(order);
            var credit = credits.SingleOrDefault(c => c.HistoryId == creditId);
            if (credit == null || credit.Amount != order.total || credit.RefundStarted ||
                credits.Any(c => c.Applied) || (!CanApply(order) && !OrderPaymentHelper.HasPaymentConfirmation(order)))
                return false;

            order.payment_status = "paid";
            AddHistory(db, order, adminId, AppliedPrefix + creditId.ToString(CultureInfo.InvariantCulture));
            return true;
        }

        public static bool CanStartRefund(orders order, Credit credit)
        {
            return !credit.RefundStarted && !credit.Refunded && !credit.HasUnverifiedRefund &&
                (!credit.Applied || OrderPaymentHelper.IsCancelled(order)) &&
                (!OrderPaymentHelper.HasPaymentConfirmation(order) || GetCredits(order).Any(c => c.Applied));
        }

        internal static bool StartRefund(QuanLyMuaBanTraSuaEntities db, orders order, int adminId, int creditId)
        {
            var credit = GetCredits(order).SingleOrDefault(c => c.HistoryId == creditId);
            if (credit == null || !CanStartRefund(order, credit)) return false;
            AddHistory(db, order, adminId, RefundStartedPrefix + creditId.ToString(CultureInfo.InvariantCulture));
            return true;
        }

        // Đối chiếu trực tiếp với dữ liệu SePay, không tin dữ liệu từ form.
        private static bool VerifyOutgoing(string reference, decimal amount, DateTime startedAt,
            out long transactionId, out string error)
        {
            transactionId = 0;
            error = "Không tìm thấy giao dịch tiền ra khớp mã, số tiền và tài khoản trên SePay.";
            string token = Setting("SePayApiToken");
            if (string.IsNullOrWhiteSpace(token) || token == "TOKEN_MOI_TAO_TREN_SEPAY" ||
                string.IsNullOrWhiteSpace(AccountNumber))
            {
                error = "Chưa cấu hình API Token SePay hoặc tài khoản ngân hàng.";
                return false;
            }
            try
            {
                string url = "https://my.sepay.vn/userapi/transactions/list?account_number=" +
                    Uri.EscapeDataString(AccountNumber) + "&reference_number=" + Uri.EscapeDataString(reference);
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "GET";
                request.Accept = "application/json";
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
                request.AllowAutoRedirect = false;
                request.Timeout = 8000;
                request.ReadWriteTimeout = 8000;
                ApiTransactionList result;
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    if (response.StatusCode != HttpStatusCode.OK) return false;
                    result = new JavaScriptSerializer().Deserialize<ApiTransactionList>(reader.ReadToEnd());
                }
                if (result == null || result.status != 200 || result.messages == null ||
                    !result.messages.success || result.transactions == null) return false;
                return MatchOutgoing(result.transactions, AccountNumber, BankCode, reference, amount, startedAt,
                    out transactionId, out error);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("SePay refund lookup: {0}", ex.GetType().Name);
                error = "Không thể đối chiếu SePay. Kiểm tra API Token, kết nối và thử lại; chưa ghi nhận hoàn tiền.";
                return false;
            }
        }

        internal static bool MatchOutgoing(IEnumerable<ApiTransaction> transactions, string accountNumber, string bankCode,
            string reference, decimal amount, DateTime startedAt, out long transactionId, out string error)
        {
            transactionId = 0;
            string bank = NormalizeBank(bankCode);
            var matches = transactions.Where(t => t != null && bank.Length > 0 &&
                string.Equals(NormalizeReference(t.reference_number), reference, StringComparison.Ordinal) &&
                string.Equals(t.account_number, accountNumber, StringComparison.Ordinal) &&
                NormalizeBank(t.bank_brand_name) == bank).Take(2).ToList();
            error = "Cần đúng một giao dịch SePay khớp mã tham chiếu và tài khoản cửa hàng.";
            if (matches.Count != 1) return false;

            var item = matches[0];
            error = "Giao dịch SePay phải là tiền ra và số tiền phải đúng bằng số tiền cần hoàn.";
            if (!decimal.TryParse(item.amount_out, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal moneyOut) ||
                !decimal.TryParse(item.amount_in, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal moneyIn) ||
                !IsVndAmount(moneyOut) || moneyOut != amount || moneyIn != 0) return false;

            error = "Giao dịch tiền ra có trước thời điểm nhận xử lý hoàn tiền hoặc thời gian không hợp lệ.";
            // SePay và lịch sử nhận xử lý dùng giờ Việt Nam. SePay chỉ trả thời gian đến giây.
            if (!DateTime.TryParseExact(item.transaction_date, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime bankTime) ||
                bankTime < startedAt.AddTicks(-(startedAt.Ticks % TimeSpan.TicksPerSecond))) return false;

            error = "SePay không trả mã định danh hợp lệ cho giao dịch tiền ra.";
            if (!long.TryParse(item.id, NumberStyles.None, CultureInfo.InvariantCulture, out long id) || id <= 0)
                return false;

            transactionId = id;
            error = null;
            return true;
        }

        public sealed class ApiTransactionList
        {
            public int status { get; set; }
            public ApiMessages messages { get; set; }
            public List<ApiTransaction> transactions { get; set; }
        }
        public sealed class ApiMessages { public bool success { get; set; } }
        public sealed class ApiTransaction
        {
            public string id { get; set; }
            public string reference_number { get; set; }
            public string account_number { get; set; }
            public string bank_brand_name { get; set; }
            public string amount_out { get; set; }
            public string amount_in { get; set; }
            public string transaction_date { get; set; }
        }

        internal static bool ConfirmRefund(QuanLyMuaBanTraSuaEntities db, orders order, int adminId,
            int creditId, string outgoingReference, decimal actualAmount, out string error)
        {
            error = "Khoản tiền này chưa được nhận xử lý hoặc đã đối chiếu hoàn tiền.";
            var credits = GetCredits(order);
            var credit = credits.SingleOrDefault(c => c.HistoryId == creditId);
            if (credit == null || !credit.RefundStarted || credit.Refunded) return false;
            outgoingReference = NormalizeReference(outgoingReference);
            error = "Nhập mã tham chiếu tiền ra và số tiền đúng bằng khoản tiền cần hoàn.";
            if (outgoingReference == null || !IsVndAmount(actualAmount) || credit.Amount != actualAmount)
                return false;
            string creditKey = creditId.ToString(CultureInfo.InvariantCulture);
            string reservationNote = RefundStartedPrefix + creditKey;
            var reservation = order.order_status_histories.FirstOrDefault(h => h.note == reservationNote);
            if (reservation == null) return false;
            long transactionId;
            if (!VerifyOutgoing(outgoingReference, actualAmount, reservation.changed_at, out transactionId, out error))
                return false;
            string outgoingId = transactionId.ToString(CultureInfo.InvariantCulture);
            string legacyIdNote = VerifiedOutPrefix + outgoingId;
            string outgoingIdSuffix = "|" + outgoingId;
            if (db.order_status_histories.Any(h => h.note == legacyIdNote ||
                (h.note.StartsWith(VerifiedRefundPrefix) && h.note.EndsWith(outgoingIdSuffix))))
            {
                error = "Giao dịch tiền ra này đã được dùng để xác nhận hoàn tiền.";
                return false;
            }
            AddHistory(db, order, adminId, VerifiedRefundPrefix + creditKey + "|" + outgoingReference + outgoingIdSuffix);
            if (OrderPaymentHelper.IsCancelled(order) && (credit.Applied ||
                (!OrderPaymentHelper.HasPaymentConfirmation(order) && credits.All(c => c.Refunded || c.HistoryId == creditId))))
                order.payment_status = "refunded";
            error = null;
            return true;
        }

        public static string GetPaymentDisplayStatus(orders order)
        {
            string status = OrderPaymentHelper.PaymentStatus(order);
            if (status != "refunded" || !OrderPaymentHelper.IsBankTransfer(order)) return status;

            var credits = GetCredits(order);
            return credits.Any(c => c.HasUnverifiedRefund) && !credits.Any(c => c.Applied && c.Refunded)
                ? RefundReviewStatus
                : status;
        }

        public static List<Credit> GetCredits(orders order)
        {
            var history = order.order_status_histories;
            var verifiedLegacyRefunds = new HashSet<int>();
            order_status_histories previous = null;
            foreach (var entry in history.OrderBy(h => h.id))
            {
                // Bản đã đối chiếu cũ lưu mã SePay ngay trước chứng từ hoàn, trong cùng giao dịch SQL.
                if (HasPrefix(entry, RefundPrefix) && previous != null &&
                    HasPrefix(previous, VerifiedOutPrefix) && previous.changed_by == entry.changed_by)
                    verifiedLegacyRefunds.Add(entry.id);
                previous = entry;
            }
            return history.Where(h => HasPrefix(h, CreditPrefix)).Select(h =>
            {
                var fields = h.note.Split('|');
                if (fields.Length != 6 || !fields[3].StartsWith("REF:", StringComparison.Ordinal) ||
                    !decimal.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out decimal amount))
                    return null;

                string id = h.id.ToString(CultureInfo.InvariantCulture);
                var reservation = history.FirstOrDefault(e => e.note == RefundStartedPrefix + id);
                var legacyRefunds = history.Where(e => HasPrefix(e, RefundPrefix + id + "|")).ToList();
                bool verifiedRefund = history.Any(e => HasPrefix(e, VerifiedRefundPrefix + id + "|")) ||
                    legacyRefunds.Any(e => verifiedLegacyRefunds.Contains(e.id));
                return new Credit
                {
                    HistoryId = h.id,
                    Reference = fields[3].Substring("REF:".Length),
                    Amount = amount,
                    Applied = fields[5] == "auto" || history.Any(e => e.note == AppliedPrefix + id),
                    RefundStarted = reservation != null,
                    RefundOwner = reservation?.changed_by,
                    Refunded = verifiedRefund,
                    HasUnverifiedRefund = !verifiedRefund && legacyRefunds.Count > 0
                };
            }).Where(c => c != null).ToList();
        }

        public sealed class Credit
        {
            public int HistoryId { get; set; }
            public string Reference { get; set; }
            public decimal Amount { get; set; }
            public bool Applied { get; set; }
            public bool RefundStarted { get; set; }
            public int? RefundOwner { get; set; }
            public bool Refunded { get; set; }
            public bool HasUnverifiedRefund { get; set; }
        }

        public static bool HasOpenReview(orders order)
        {
            int closed = order.order_status_histories.Where(h => HasPrefix(h, ClosePrefix))
                .Select(h => h.id).DefaultIfEmpty().Max();
            return order.order_status_histories.Any(h => h.id > closed &&
                (HasPrefix(h, ReviewPrefix) ||
                 (HasPrefix(h, CreditPrefix) && h.note.EndsWith(ReviewSuffix, StringComparison.Ordinal))));
        }

        public static bool RequiresBankReview(orders order)
        {
            string note = order.order_status_histories.Where(h => HasPrefix(h, ClosePrefix))
                .OrderByDescending(h => h.id).Select(h => h.note).FirstOrDefault();
            return note == ClosePrefix + "bank";
        }

        internal static void RequestReview(QuanLyMuaBanTraSuaEntities db, orders order, string reference)
        {
            int lastClose = order.order_status_histories.Where(h => HasPrefix(h, ClosePrefix))
                .Select(h => h.id).DefaultIfEmpty().Max();
            string note = ReviewPrefix + reference;
            if (!order.order_status_histories.Any(h => h.id > lastClose &&
                (h.note == note || (reference.Length == 0 && HasPrefix(h, ReviewPrefix)))))
                AddHistory(db, order, order.user_id, note);
        }

        internal static void CloseReview(QuanLyMuaBanTraSuaEntities db, orders order, int adminId, bool bank)
        {
            if (HasOpenReview(order))
                AddHistory(db, order, adminId, ClosePrefix + (bank ? "bank" : "closed"));
        }

        internal static bool ClaimPopup(QuanLyMuaBanTraSuaEntities db, orders order, Guid attempt)
        {
            string existing = order.order_status_histories.Where(h => HasPrefix(h, PopupPrefix))
                .Select(h => h.note).FirstOrDefault();
            string note = PopupPrefix + attempt.ToString("N");
            if (existing != null) return existing == note;
            AddHistory(db, order, order.user_id, note);
            return true;
        }

        public static bool IsVisibleHistory(order_status_histories history)
        {
            return !HasPrefix(history, CheckoutPrefix) && !HasPrefix(history, PopupPrefix) && !HasPrefix(history, VerifiedOutPrefix);
        }

        public static bool IsWebhookHistory(order_status_histories history)
        {
            return (HasPrefix(history, CreditPrefix) && !HasPrefix(history, CreditPrefix + "0|")) ||
                history.note == ClosePrefix + "auto";
        }

        public static string DescribeHistory(order_status_histories history)
        {
            if (HasPrefix(history, ReviewPrefix))
            {
                string reference = history.note.Substring(ReviewPrefix.Length);
                return "Khách yêu cầu tra soát" + (reference.Length == 0 ? "." : ". Mã khách cung cấp: " + reference);
            }
            if (HasPrefix(history, ClosePrefix))
                return history.note == ClosePrefix + "bank"
                    ? "Cửa hàng chưa ghi nhận tiền vào. Đã hướng dẫn khách liên hệ ngân hàng."
                    : "Đã kết thúc tra soát.";
            if (HasPrefix(history, CreditPrefix))
            {
                string[] fields = history.note.Split('|');
                if (fields.Length == 6)
                    return "Tiền vào " + fields[4] + " ₫ · " + fields[3] +
                        (fields[5] == "auto" ? " · Đã ghi nhận thanh toán." : " · Cần đối soát.");
            }
            if (HasPrefix(history, AppliedPrefix)) return "Đã gắn giao dịch tiền vào #" + history.note.Substring(AppliedPrefix.Length) + " với đơn hàng.";
            if (HasPrefix(history, RefundStartedPrefix)) return "Đã nhận xử lý hoàn tiền cho chứng từ #" + history.note.Substring(RefundStartedPrefix.Length) + ".";
            if (HasPrefix(history, VerifiedRefundPrefix))
            {
                string[] fields = history.note.Split('|');
                if (fields.Length == 5) return "Đã đối chiếu hoàn tiền trên SePay cho chứng từ #" + fields[2] + ". Mã tiền ra: " + fields[3];
            }
            if (HasPrefix(history, RefundPrefix))
            {
                string[] fields = history.note.Split('|');
                if (fields.Length == 4) return "Đã nhập mã hoàn tiền cho chứng từ #" + fields[2] + ". Mã tiền ra: " + fields[3];
            }
            return string.IsNullOrWhiteSpace(history.note) ? "—" : history.note;
        }

        private static bool HasPrefix(order_status_histories history, string prefix)
        {
            return history.note != null && history.note.StartsWith(prefix, StringComparison.Ordinal);
        }

        internal static void AddHistory(QuanLyMuaBanTraSuaEntities db, orders order, int actor, string note)
        {
            db.order_status_histories.Add(new order_status_histories
            {
                order_id = order.id,
                old_status = order.status,
                new_status = order.status,
                changed_by = actor,
                changed_at = DateTime.Now,
                note = note
            });
        }
    }
}
