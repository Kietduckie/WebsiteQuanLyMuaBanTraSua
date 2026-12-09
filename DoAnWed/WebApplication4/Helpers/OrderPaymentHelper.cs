using System;
using System.Linq;
using WebApplication4.Models;

namespace WebApplication4.Helpers
{
    public static class OrderPaymentHelper
    {
        public const string ReceiptNote = "Khách hàng xác nhận đã nhận món.";

        public static string PaymentStatus(orders order)
        {
            string status = (order.payment_status ?? "").Trim().ToLowerInvariant();
            // Checkout records the customer's transfer declaration. The payment is settled by the admin.
            return IsBankTransfer(order) && status == "unpaid" && !IsCancelled(order) ? "paid" : status;
        }

        public static bool IsBankTransfer(orders order)
        {
            return string.Equals(order.payment_method?.Trim(), "BANK_QR", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsCashOnDelivery(orders order)
        {
            return string.Equals(order.payment_method?.Trim(), "COD", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsDelivered(orders order)
        {
            return string.Equals(order.status?.Trim(), "completed", StringComparison.OrdinalIgnoreCase);
        }

        public static bool HasCustomerReceipt(orders order)
        {
            return order.order_status_histories.Any(history =>
                history.changed_by == order.user_id && history.note == ReceiptNote &&
                history.old_status == "completed" && history.new_status == "completed");
        }

        public static bool HasPaymentConfirmation(orders order)
        {
            return string.Equals(order.payment_status?.Trim(), "paid", StringComparison.OrdinalIgnoreCase);
        }

        public static bool CanConfirmPayment(orders order)
        {
            return !IsCancelled(order) && PaymentStatus(order) != "cancelled" &&
                !HasPaymentConfirmation(order) &&
                (!IsCashOnDelivery(order) || (IsDelivered(order) && HasCustomerReceipt(order)));
        }

        private static bool IsCancelled(orders order)
        {
            string status = (order.status ?? "").Trim().ToLowerInvariant();
            return status == "cancelled" || status == "canceled";
        }

        // Call within the transaction that saves the order change and its history entry.
        internal static orders LockOrder(QuanLyMuaBanTraSuaEntities db, int id)
        {
            return db.orders.SqlQuery("SELECT * FROM orders WITH (UPDLOCK, ROWLOCK) WHERE id = @p0", id)
                .SingleOrDefault();
        }
    }
}
