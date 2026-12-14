using System;
using System.Collections.Generic;
using WebApplication4.Services;

namespace WebApplication4.Models
{
    public class VoucherPageViewModel
    {
        public bool ShowSaved { get; set; }
        public bool WalletUnavailable { get; set; }
        public DynamicOfferDto CurrentOffer { get; set; }
        public List<promotions> Promotions { get; set; }
        public List<WalletVoucherDto> SavedVouchers { get; set; }
    }

    /// <summary>
    /// Phiếu giảm giá đã lưu vào ví của người dùng hoặc khách vãng lai (voucher wallet).
    /// Bao gồm voucher động (VOUCHER XXX) và voucher thưởng từ vòng quay.
    /// </summary>
    public class user_vouchers
    {
        public int id { get; set; }
        public int? user_id { get; set; }
        public string guest_key { get; set; }
        public int? promotion_id { get; set; }
        public int? dynamic_offer_id { get; set; }
        public string dynamic_code { get; set; }        // e.g. VOUCHER A3B
        public string discount_type { get; set; }       // 'amount' | 'percent'
        public decimal discount_value { get; set; }
        public decimal min_order_amount { get; set; }
        public string source { get; set; }              // 'dynamic' | 'wheel'
        public DateTime saved_at { get; set; }
        public DateTime expires_at { get; set; }
        public DateTime? used_at { get; set; }
        public int? used_order_id { get; set; }

        // navigation
        public virtual users users { get; set; }
    }

    /// <summary>
    /// Ưu đãi VOUCHER động đang chạy (mỗi 5 phút một đợt, lưu giờ UTC).
    /// </summary>
    public class dynamic_voucher_offers
    {
        public int id { get; set; }
        public string code { get; set; }                // VOUCHER A3B
        public string discount_type { get; set; }
        public decimal discount_value { get; set; }
        public decimal min_order_amount { get; set; }
        public string tier_label { get; set; }          // e.g. 'bronze_5k', 'silver_3pct'
        public DateTime created_at { get; set; }
        public DateTime expires_at { get; set; }
    }

    /// <summary>
    /// Vòng quay thưởng: một lượt quay tương ứng với một đơn hàng đủ điều kiện.
    /// </summary>
    public class reward_wheel_spins
    {
        public int id { get; set; }
        public int order_id { get; set; }
        public int user_id { get; set; }
        public int spin_result_pct { get; set; }        // 8 | 10 | 12 | 50
        public int? user_voucher_id { get; set; }
        public DateTime? spun_at { get; set; }
        public DateTime created_at { get; set; }

        // navigation
        public virtual orders orders { get; set; }
    }

    /// <summary>
    /// Cấu hình ứng dụng (key-value).
    /// </summary>
    public class appconfig
    {
        public string config_key { get; set; }
        public string config_value { get; set; }
        public DateTime updated_at { get; set; }
    }
}
