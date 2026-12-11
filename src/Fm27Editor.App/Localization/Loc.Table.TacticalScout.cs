namespace Fm27Editor.App;

public static partial class Loc
{
    static partial void RegisterTacticalScout(Dictionary<string, string> m)
    {
        // Navigation & toolbar
        m["Tactical Scout"] = "Tuyển trạch Chiến thuật";
        m["Tactical Scout — Custom 2-Phase FM27 Formation Filter"] = "Tuyển trạch Chiến thuật — Lọc cầu thủ theo đội hình 2 pha FM27";
        m["Preset"] = "Mẫu";
        m["Save JSON"] = "Lưu JSON";
        m["Load JSON"] = "Tải JSON";
        m["Import Active Tactic TI"] = "Lấy TI từ Tactic đang dùng";
        m["Read In-Possession and Out-of-Possession Team Instructions from the active human team's tactic in RAM"] =
            "Đọc chỉ thị chiến thuật 2 pha từ tactic đang dùng trong RAM của đội người chơi";
        m["Auto Pick Best XI"] = "Tự xếp Best XI";
        m["Find the globally optimal 11-player lineup using the Hungarian algorithm (no duplicate players)"] =
            "Tìm đội hình 11 người tối ưu toàn cục bằng thuật toán Hungarian (không trùng cầu thủ)";

        // Presets
        m["4-3-3 OOP → 3-2-5 IP"] = "4-3-3 OOP → 3-2-5 IP";
        m["4-4-2 OOP → 4-2-3-1 IP"] = "4-4-2 OOP → 4-2-3-1 IP";
        m["3-4-2-1"] = "3-4-2-1";

        // 2D Pitch & Slot Config
        m["Tactical Pitch (24 Cells)"] = "Sân chiến thuật (24 ô)";
        m["In Possession (IP)"] = "Có bóng (IP)";
        m["Out of Possession (OOP)"] = "Không bóng (OOP)";
        m["Sync OOP to IP"] = "Đồng bộ OOP theo IP";
        m["Copy IP positions to OOP and resolve matching OOP roles"] = "Chép vị trí pha Có bóng sang Không bóng và tự chọn vai trò OOP phù hợp";
        m["Swap Slot"] = "Hoán đổi vị trí";
        m["Click another outfield slot to swap positions with the selected slot"] = "Nhấn vào một slot khác (ngoài GK) để hoán đổi vị trí với slot đang chọn";
        m["Slot #{0} Config"] = "Cấu hình Slot #{0}";
        m["IP Role"] = "Vai trò Có bóng (IP)";
        m["OOP Role"] = "Vai trò Không bóng (OOP)";
        m["Player Instructions (IP & OOP)"] = "Chỉ thị cá nhân (PI: IP & OOP)";
        m["In Possession PI"] = "Chỉ thị Có bóng (IP)";
        m["Out of Possession PI"] = "Chỉ thị Không bóng (OOP)";

        // Player Instructions
        m["Take More Risks"] = "Chuyền mạo hiểm hơn";
        m["Shorter Passing"] = "Chuyền ngắn hơn";
        m["More Direct Passes"] = "Chuyền trực diện hơn";
        m["Dribble More"] = "Rê bóng nhiều hơn";
        m["Dribble Less"] = "Ít rê bóng";
        m["Shoot More Often"] = "Sút nhiều hơn";
        m["Shoot Less Often"] = "Ít sút xa";
        m["Get Further Forward"] = "Dâng cao tấn công";
        m["Hold Position"] = "Giữ vị trí";
        m["Roam From Position"] = "Di chuyển tự do";
        m["Move Into Channels"] = "Chạy vào khe nách";
        m["Stay Wider"] = "Bám biên rộng";
        m["Cut Inside With Ball"] = "Cắt vào trung lộ";
        m["Cross More Often"] = "Tạt bóng nhiều hơn";
        m["Tackle Harder"] = "Vào bóng quyết liệt";
        m["Ease Off Tackles"] = "Hạn chế tắc bóng";
        m["Mark Tighter"] = "Theo kèm sát";
        m["Trigger Press More"] = "Áp sát nhiều hơn";
        m["Trigger Press Less"] = "Giảm áp sát";
        m["Close Down More"] = "Băng vào áp sát";

        // Team Instructions
        m["Team Instructions"] = "Chỉ thị toàn đội (TI)";
        m["Passing & Tempo"] = "Chuyền bóng & Nhịp độ";
        m["Build-Up & Transition Attack"] = "Triển khai & Chuyển trạng thái tấn công";
        m["Chance Creation & Final Third"] = "Tạo cơ hội & 1/3 cuối sân";
        m["Line of Engagement & Transition Defence"] = "Tuyến pressing & Chuyển trạng thái phòng ngự";
        m["Pressing & Defensive Line"] = "Áp sát & Hàng phòng ngự";
        m["Pressing Trap & Tackling"] = "Bẫy pressing & Tranh chấp";

        m["Passing Directness"] = "Độ trực diện chuyền bóng";
        m["Tempo"] = "Nhịp độ";
        m["Creative Freedom"] = "Tự do sáng tạo";
        m["Play Out of Defence"] = "Phát triển bóng từ tuyến dưới";
        m["GK Distribution"] = "Phát bóng của Thủ môn";
        m["When Possession Won"] = "Khi đoạt lại bóng";
        m["Focus Play"] = "Hướng triển khai bóng";
        m["Attacking Width"] = "Độ rộng tấn công";
        m["Pass Into Space"] = "Chọc khe vào khoảng trống";
        m["Flank Support"] = "Hỗ trợ hành lang biên";
        m["Crossing Style"] = "Kiểu tạt bóng";
        m["Work Ball Into Box"] = "Phối hợp vào vòng cấm";
        m["Line of Engagement"] = "Tuyến gây áp lực";
        m["When Possession Lost"] = "Khi mất bóng";
        m["Prevent Short GK Distribution"] = "Ngăn thủ môn phát bóng ngắn";
        m["Defensive Line"] = "Chiều cao hàng thủ";
        m["Trigger Press"] = "Cường độ pressing";
        m["Defensive Line Step"] = "Cách giữ cự ly hàng thủ";
        m["Pressing Trap"] = "Bẫy pressing";
        m["Tackling"] = "Tranh chấp";

        // TI Options
        m["Much Shorter"] = "Rất ngắn";
        m["Shorter"] = "Ngắn";
        m["Standard"] = "Tiêu chuẩn";
        m["More Direct"] = "Trực diện hơn";
        m["Much More Direct"] = "Rất trực diện";
        m["Much Lower"] = "Rất chậm / Rất thấp";
        m["Lower"] = "Chậm / Thấp";
        m["Higher"] = "Nhanh / Cao";
        m["Much Higher"] = "Rất nhanh / Rất cao";
        m["Be More Disciplined"] = "Kỷ luật hơn";
        m["Default"] = "Mặc định";
        m["Be More Expressive"] = "Sáng tạo hơn";
        m["Short Roll Out"] = "Ném / Chuyền ngắn";
        m["Long Kicks"] = "Phát bóng dài";
        m["Counter"] = "Phản công nhanh";
        m["Hold Shape"] = "Giữ cự ly đội hình";
        m["Through Middle"] = "Đánh trung lộ";
        m["Down Flanks"] = "Đánh hai biên";
        m["Fairly Narrow"] = "Khá hẹp";
        m["Narrow"] = "Hẹp";
        m["Wide"] = "Rộng";
        m["Fairly Wide"] = "Khá rộng";
        m["Overlap"] = "Chồng biên (Overlap)";
        m["Underlap"] = "Bó trong (Underlap)";
        m["Low Crosses"] = "Tạt sệt";
        m["Whipped Crosses"] = "Tạt xoáy căng";
        m["Floated Crosses"] = "Tạt bổng";
        m["High Press"] = "Pressing tầm cao";
        m["Mid Block"] = "Khối trung bình";
        m["Low Block"] = "Khối phòng ngự thấp";
        m["Counter-Press"] = "Phản pressing (Counter-Press)";
        m["Regroup"] = "Lùi về tổ chức lại";
        m["Much Less Often"] = "Rất ít";
        m["Less Often"] = "Ít hơn";
        m["More Often"] = "Thường xuyên hơn";
        m["Much More Often"] = "Rất thường xuyên";
        m["Step Up More"] = "Dâng bẫy việt vị";
        m["Drop Off More"] = "Lùi bọc lót";
        m["Trap Outside"] = "Ép ra biên";
        m["Trap Inside"] = "Ép vào trung lộ";
        m["Get Stuck In"] = "Vào bóng quyết liệt";
        m["Stay On Feet"] = "Giữ trụ chắc chắn";

        // IP/OOP weight
        m["Phase Weight (IP / OOP)"] = "Tỷ trọng pha (IP / OOP)";
        m["Possession 65/35"] = "Kiểm soát 65/35";
        m["Balanced 50/50"] = "Cân bằng 50/50";
        m["Counter 35/65"] = "Phản công 35/65";
        m["IP {0}% / OOP {1}%"] = "IP {0}% / OOP {1}%";

        // Market filters & options
        m["Source"] = "Nguồn";
        m["All DB"] = "Toàn bộ DB";
        m["My Club"] = "CLB của tôi";
        m["Free Agents"] = "Tự do";
        m["Expiring ≤ 6m"] = "Hết HĐ ≤ 6 tháng";
        m["Allow position retraining"] = "Cho phép train lại vị trí";
        m["Include Player Traits"] = "Tính Player Traits";
        m["Include Hidden & Personality"] = "Tính Hidden & Personality";
        m["Best XI Lineup"] = "Đội hình Best XI";
        m["Best XI Average: {0:0.0}% ({1}/11)"] = "Trung bình Best XI: {0:0.0}% ({1}/11)";
        m["Top {0:N0} for Slot #{1} ({2} → {3}) · scanned {4:N0} players in {5:0.0} ms"] =
            "Top {0:N0} cho Slot #{1} ({2} → {3}) · đã quét {4:N0} cầu thủ trong {5:0.0} ms";
        m["Best XI: {0}/11 assigned · avg {1:0.0}% · {2:0.0} ms"] =
            "Best XI: đã xếp {0}/11 · TB {1:0.0}% · {2:0.0} ms";
        m["Load Game to scan players with Tactical Scout."] = "Hãy Tải dữ liệu Game để quét cầu thủ bằng Tuyển trạch Chiến thuật.";
        m["Imported Team Instructions from active tactic."] = "Đã lấy chỉ thị toàn đội (TI) từ tactic đang dùng.";
        m["No human-managed active tactic found in RAM."] = "Không tìm thấy tactic đang dùng của HLV người chơi trong RAM.";
        m["Saved tactical setup to JSON."] = "Đã lưu cấu hình chiến thuật ra JSON.";
        m["Loaded tactical setup from JSON."] = "Đã tải cấu hình chiến thuật từ JSON.";

        // Result tables
        m["Slot"] = "Slot";
        m["IP → OOP"] = "IP → OOP";
        m["Total %"] = "Tổng %";
        m["IP %"] = "IP %";
        m["OOP %"] = "OOP %";
        m["Trait/Risk"] = "Trait/Rủi ro";
        m["Tac Fam %"] = "Quen CT %";
        m["Overall tactical fit score (0–100%)"] = "Điểm phù hợp chiến thuật tổng hợp (0–100%)";
        m["In-Possession fit score (0–100%)"] = "Điểm phù hợp pha Có bóng (0–100%)";
        m["Out-of-Possession fit score (0–100%)"] = "Điểm phù hợp pha Không bóng (0–100%)";
        m["Net adjustment from Preferred Moves traits and Hidden/Personality attributes"] =
            "Điều chỉnh từ tuyệt kỹ cá nhân (Preferred Moves) và chỉ số ẩn / tính cách";
        m["Average Player Tactical Understanding from live RAM (reference only, not included in score)"] =
            "Độ thấu hiểu chiến thuật trung bình từ RAM (chỉ tham khảo, không cộng vào điểm)";
        m["Matched Traits"] = "Traits hợp chiến thuật";
        m["Conflicting Traits"] = "Traits xung khắc";
        m["Hidden / Personality Adjustment"] = "Điều chỉnh Hidden / Tính cách";
        m["Top 50 Candidates"] = "Top 50 ứng viên";
        m["Save Tactical Setup"] = "Lưu cấu hình chiến thuật";
        m["Load Tactical Setup"] = "Tải cấu hình chiến thuật";
    }
}
