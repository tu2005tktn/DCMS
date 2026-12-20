namespace DCMS.Infrastructure.DevelopmentData;

// The treatment stories. Days count from the day the seed runs: -30 is a month ago, 0 today, 5 in five days. A day the
// dentist is off moves to the nearest working day. A story stops at the first appointment that is not over yet, so
// "today" and later sessions show up as the queue, the open dossiers and the coming follow-ups.
public sealed partial class ClinicDataSeeder
{
    // Where: FDI teeth ("16, 26", one finding each) or a region in words.
    private sealed record Finding(string Where, string Condition, string Diagnosis, string Surfaces = "");
    private sealed record Film(string Service, string Region, string Reason, string Result, string Reading);
    private sealed record PlanLine(string Service, string? Region = null, int Quantity = 1, int DiscountPercent = 0, string? DiscountReason = null);
    private sealed record Lab(string Type, string Teeth, int Jaws = 0, string? Shade = null, int Days = 5, string? Rework = null, bool Late = false);
    // Extra work is recorded without a plan item (e.g. each monthly brace adjustment). Deliver: the lab work goes to the patient.
    private sealed record Work(string Service, string Note, Lab? Lab = null, bool Extra = false, bool Deliver = false);
    private sealed record Money(string Kind, long AmountVnd, string Method);
    private sealed record Session(int Day, Work[] Work, Money[]? Money = null, RxSet? Rx = null, int? At = null, string? Missed = null);
    private sealed record RxItem(string Code, int Quantity, string Instructions);
    private sealed record RxSet(string Diagnosis, string Advice, RxItem[] Items);

    private sealed record Case(string Patient, string Dentist, int Day, string Symptoms, Finding[] Findings, string Advice)
    {
        public int? At { get; init; }
        public Film[] Films { get; init; } = [];
        public PlanLine[] Plan { get; init; } = [];
        public Session[] Sessions { get; init; } = [];
        public bool Close { get; init; }
        public string? Notes { get; init; }
        public string? ReturnNeed { get; init; }
        public string? Referral { get; init; }
        // The patient stops the treatment after the last session.
        public string? StopReason { get; init; }
        // The patient never came: the dossier is deleted and its deposit kept.
        public string? DeleteReason { get; init; }
        public int DeleteDay { get; init; }
        public RxSet? Rx { get; init; }
    }

    private const string Cash = "Cash";
    private const string Transfer = "Transfer";
    private static Money[] Full(string method = Cash) => [new("Full", 0, method)];
    private static Money[] Part(long amountVnd, string method = Cash) => [new("Part", amountVnd, method)];
    private static Money[] Deposit(long amountVnd, string method = Transfer) => [new("Deposit", amountVnd, method)];
    private static Work Do(string service, string note, Lab? lab = null, bool deliver = false) => new(service, note, lab, Deliver: deliver);
    private static Work Extra(string service, string note) => new(service, note, Extra: true);

    private const string Periapical = "Chụp phim quanh chóp";
    private const string Panorama = "Chụp phim panorama";
    private const string Bitewing = "Chụp phim cánh cắn (Bitewing)";
    private const string Cephalometric = "Chụp phim sọ nghiêng (Cephalometric)";
    private const string ConeBeam = "Chụp CT Cone Beam";
    private const string Impression = "Lấy dấu, thử khung phục hình";
    private const string Fitting = "Gắn phục hình, giao hàm";
    private const string Review = "Tái khám";
    private const string Scale = "Cạo vôi răng, đánh bóng";
    private const string Stitches = "Cắt chỉ, tái khám sau nhổ";
    private const string Tighten = "Tái khám siết niềng răng";

    private static readonly RxSet AfterExtraction = new("Sau nhổ răng", "Cắn gạc 30 phút, không súc miệng mạnh và không khạc nhổ trong 24 giờ đầu. Chườm lạnh ngoài má.",
    [
        new("MED-STARTER-003", 15, "Uống 1 viên x 3 lần/ngày sau ăn, trong 5 ngày"),
        new("MED-STARTER-002", 9, "Uống 1 viên x 3 lần/ngày sau ăn khi đau, tối đa 3 ngày"),
        new("MED-STARTER-005", 250, "Súc miệng 10 ml x 2 lần/ngày, bắt đầu từ ngày thứ hai"),
    ]);
    private static readonly RxSet AfterExtractionGentle = new("Sau nhổ răng (bệnh nhân có bệnh nền)", "Cắn gạc 45 phút. Tiếp tục thuốc huyết áp, tim mạch như bác sĩ chuyên khoa đã kê.",
    [
        new("MED-STARTER-003", 15, "Uống 1 viên x 3 lần/ngày sau ăn, trong 5 ngày"),
        new("MED-STARTER-001", 12, "Uống 1 viên mỗi 6 giờ khi đau, không quá 4 viên/ngày"),
        new("MED-STARTER-005", 250, "Súc miệng 10 ml x 2 lần/ngày, bắt đầu từ ngày thứ hai"),
    ]);
    private static readonly RxSet AfterExtractionAllergy = new("Sau nhổ răng (dị ứng Penicillin)", "Bệnh nhân dị ứng Penicillin: không dùng Amoxicillin và các thuốc cùng nhóm.",
    [
        new("MED-STARTER-008", 15, "Uống 1 viên x 3 lần/ngày với nhiều nước, trong 5 ngày"),
        new("MED-STARTER-001", 12, "Uống 1 viên mỗi 6 giờ khi đau, không quá 4 viên/ngày"),
        new("MED-STARTER-007", 20, "Ngậm dưới lưỡi 2 viên x 2 lần/ngày"),
    ]);
    private static readonly RxSet Pulpitis = new("Viêm tủy răng", "Tránh nhai bên răng đang điều trị, không bỏ dở điều trị khi hết đau.",
    [
        new("MED-STARTER-002", 9, "Uống 1 viên x 3 lần/ngày sau ăn khi đau"),
        new("MED-STARTER-001", 10, "Uống 1 viên khi đau nhiều, cách Ibuprofen ít nhất 3 giờ"),
    ]);
    private static readonly RxSet Abscess = new("Áp xe răng", "Súc miệng nước muối ấm, quay lại ngay nếu sưng lan, sốt cao hoặc khó há miệng.",
    [
        new("MED-STARTER-006", 20, "Uống 2 viên x 2 lần/ngày sau ăn, trong 5 ngày"),
        new("MED-STARTER-001", 15, "Uống 1 viên mỗi 6 giờ khi đau hoặc sốt"),
        new("MED-STARTER-007", 20, "Ngậm dưới lưỡi 2 viên x 2 lần/ngày"),
    ]);
    private static readonly RxSet AfterImplant = new("Sau cấy ghép Implant", "Ăn mềm bên đối diện trong 2 tuần, không hút thuốc, không dùng ống hút.",
    [
        new("MED-STARTER-009", 14, "Uống 1 viên x 2 lần/ngày ngay đầu bữa ăn, trong 7 ngày"),
        new("MED-STARTER-001", 15, "Uống 1 viên mỗi 6 giờ khi đau"),
        new("MED-STARTER-005", 250, "Súc miệng 10 ml x 2 lần/ngày trong 2 tuần"),
    ]);
    private static readonly RxSet Periodontal = new("Viêm nha chu", "Chải răng đúng cách, dùng chỉ nha khoa hoặc bàn chải kẽ mỗi ngày.",
    [
        new("MED-STARTER-010", 1, "Bôi lên vùng nướu sau khi chải răng, 2 lần/ngày"),
        new("MED-STARTER-005", 250, "Súc miệng 10 ml x 2 lần/ngày, không quá 2 tuần"),
    ]);
    private static readonly RxSet Ulcer = new("Loét áp-tơ", "Tránh đồ cay nóng. Tái khám nếu vết loét không lành sau 2 tuần.",
    [
        new("MED-STARTER-022", 1, "Bôi lớp mỏng lên vết loét sau ăn và trước khi ngủ"),
        new("MED-STARTER-005", 250, "Súc miệng 10 ml x 2 lần/ngày"),
    ]);

    private static int Teeth(string where) => where.Split(',').Length;

    // ---- Short, common treatments ----

    private static Case Scaling(string patient, string dentist, int day, int? at = null, string method = Cash) =>
        new(patient, dentist, day, "Chảy máu nướu khi chải răng, nhiều vôi răng, miệng có mùi.",
            [new("Toàn hàm", "Vôi răng trên và dưới nướu độ 2, nướu viền đỏ, chảy máu khi thăm khám", "Viêm lợi, nướu")],
            "Chải răng 2 lần/ngày, dùng chỉ nha khoa, cạo vôi định kỳ 6 tháng.")
        {
            At = at, Plan = [new(Scale)], Close = true,
            Sessions = [new(day, [Do(Scale, "Lấy vôi siêu âm 2 hàm, đánh bóng, hướng dẫn vệ sinh răng miệng.")], Full(method))]
        };

    private static Case Filling(string patient, string dentist, int day, string teeth, string surfaces, int? at = null, string method = Cash) =>
        new(patient, dentist, day, "Giắt thức ăn và ê buốt khi uống lạnh, hết ngay sau khi ngừng kích thích.",
            [new(teeth, "Lỗ sâu ngà, đáy cứng, gõ không đau, tủy còn sống", "Sâu ngà răng", surfaces)],
            "Tránh nhai đồ cứng trong 24 giờ, tái khám nếu ê buốt kéo dài quá 1 tuần.")
        {
            At = at, Close = true,
            Films = [new(Bitewing, teeth, "Đánh giá độ sâu lỗ sâu và mặt bên", "Vùng thấu quang ở ngà răng, chưa tới buồng tủy.", "Sâu ngà, chưa tổn thương tủy, chỉ định trám composite.")],
            Plan = [new("Trám răng composite", teeth, Teeth(teeth))],
            Sessions = [new(day, [Do("Trám răng composite", "Nạo sạch ngà mủn, etching, bonding, trám composite từng lớp, chỉnh khớp cắn.")], Full(method))]
        };

    private static Case ChildPrevention(string patient, string dentist, int day) =>
        new(patient, dentist, day, "Phụ huynh đưa trẻ đến kiểm tra răng định kỳ.",
            [new("16, 26, 36, 46", "Răng cối lớn mới mọc, hố rãnh sâu, có đốm trắng đục sớm", "Sâu men răng", "O")],
            "Phụ huynh chải răng cùng trẻ buổi tối, hạn chế bánh kẹo, bôi fluor lại sau 6 tháng.")
        {
            Plan = [new("Trám bít hố rãnh", "16, 26, 36, 46", 4), new("Bôi fluor")], Close = true,
            Sessions = [new(day, [Do("Trám bít hố rãnh", "Làm sạch hố rãnh, etching, đặt sealant 4 răng cối lớn."), Do("Bôi fluor", "Bôi vecni fluor toàn bộ 2 hàm.")], Full())]
        };

    private static Case Extraction(string patient, string dentist, int day, string tooth, RxSet rx) =>
        new(patient, dentist, day, "Răng vỡ lớn lâu ngày, đau khi nhai, không muốn giữ lại.",
            [new(tooth, "Thân răng vỡ dưới nướu, lung lay độ 2, không còn khả năng phục hồi", "Chân răng bị hư/hỏng")],
            "Giữ gạc theo hướng dẫn, ăn mềm và nguội ngày đầu, tái khám cắt chỉ sau 7 ngày.")
        {
            Films = [new(Periapical, tooth, "Đánh giá chân răng trước nhổ", "Chân răng còn sót, tiêu xương quanh chóp nhẹ.", "Chỉ định nhổ, tiên lượng không khó.")],
            Plan = [new("Nhổ răng nhiều chân, nhổ chân răng còn sót", tooth), new(Stitches, tooth)], Close = true,
            Sessions =
            [
                new(day, [Do("Nhổ răng nhiều chân, nhổ chân răng còn sót", "Gây tê tại chỗ, chia chân và nhổ, nạo sạch ổ răng, khâu 2 mũi, cầm máu tốt.")], Full(), rx),
                new(day + 7, [Do(Stitches, "Vết thương lành tốt, cắt 2 mũi chỉ, không nhiễm trùng.")], Full())
            ]
        };

    private static Case LowerWisdom(string patient, string dentist, int day, string tooth, string method = Cash) =>
        new(patient, dentist, day, "Đau vùng góc hàm từng đợt, sưng nướu phía trong cùng, há miệng hơi khó.",
            [new(tooth, "Răng khôn mọc lệch gần, lợi trùm viêm, giắt thức ăn", "Răng khôn mọc lệch/ngầm")],
            "Chườm lạnh 24 giờ đầu, ăn mềm, không hút thuốc, cắt chỉ sau 7 ngày.")
        {
            Films = [new(Panorama, "Toàn hàm", "Đánh giá răng khôn và ống thần kinh răng dưới", "Răng khôn hàm dưới lệch gần độ 1-2, chân răng cách ống thần kinh an toàn.", "Chỉ định nhổ tiểu phẫu.")],
            Plan = [new("Nhổ răng khôn hàm dưới độ 1-2", tooth), new(Stitches, tooth)], Close = true,
            Sessions =
            [
                new(day, [Do("Nhổ răng khôn hàm dưới độ 1-2", "Gây tê vùng, mở vạt, chia cắt thân răng, lấy răng, bơm rửa, khâu 3 mũi.")], Full(method), AfterExtraction),
                new(day + 7, [Do(Stitches, "Cắt chỉ, vết mổ khô, há miệng bình thường.")], Full())
            ]
        };

    private static Case Cervical(string patient, string dentist, int day, string teeth) =>
        new(patient, dentist, day, "Ê buốt khi chải răng và uống nước lạnh.",
            [new(teeth, "Mòn hình chêm cổ răng, lộ ngà, chưa sâu", "Mòn cổ răng", "B"), new("Toàn hàm", "Ê buốt nhiều răng khi thổi hơi", "Răng bị ê buốt")],
            "Dùng bàn chải lông mềm, chải xoay tròn, kem đánh răng chống ê buốt.")
        {
            Plan = [new("Hàn cổ răng", teeth, Teeth(teeth)), new("Điều trị ê buốt răng")], Close = true,
            Sessions = [new(day, [Do("Hàn cổ răng", "Làm sạch, cô lập, trám composite lỏng vùng cổ răng."), Do("Điều trị ê buốt răng", "Bôi chất chống ê buốt các răng còn lại.")], Full())]
        };

    private static Case Whitening(string patient, string dentist, int day, int discount, string? reason) =>
        new(patient, dentist, day, "Muốn răng sáng hơn để chụp ảnh cưới.",
            [new("Toàn hàm", "Răng sậm màu A3.5, không có miếng trám hở, nướu khỏe", "Răng bị nhiễm màu, ố")],
            "Kiêng thực phẩm sậm màu 2 tuần. Có thể ê buốt nhẹ 1-2 ngày.")
        {
            Plan = [new(Scale), new("Tẩy trắng răng tại ghế", null, 1, discount, reason), new(Review)], Close = true,
            Sessions =
            [
                new(day, [Do(Scale, "Làm sạch vôi răng và mảng màu trước khi tẩy."), Do("Tẩy trắng răng tại ghế", "Che nướu, tẩy 3 lượt x 15 phút, màu từ A3.5 lên A1.")], Full(Transfer)),
                new(day + 10, [Do(Review, "Màu răng ổn định, không còn ê buốt.")])
            ]
        };

    // ---- Root canals and crowns ----

    private static readonly Finding[] NoFindings = [];

    private static Case MolarRootCanalAndCrown(string patient, string dentist, int day, string tooth, Session[] sessions, bool close, int? at = null) =>
        new(patient, dentist, day, "Đau nhức tự nhiên về đêm, lan lên thái dương, uống thuốc giảm đau không hết.",
            [new(tooth, "Lỗ sâu lớn mặt nhai sát tủy, đau kéo dài khi thử lạnh, gõ dọc đau nhẹ", "Viêm tủy răng", "O, D")],
            "Không nhai bên răng đang điều trị, đến đúng hẹn để hoàn tất ống tủy và bọc mão.")
        {
            At = at, Close = close, Sessions = sessions,
            Films = [new(Periapical, tooth, "Đánh giá buồng tủy và vùng chóp", "Lỗ sâu thông buồng tủy, dây chằng nha chu giãn nhẹ, chưa có tổn thương chóp.", "Viêm tủy không hồi phục, chỉ định điều trị tủy và bọc mão.")],
            Plan =
            [
                new("Mở tủy giảm đau", tooth), new("Trám tạm", tooth), new("Điều trị tủy răng hàm lớn", tooth), new("Chốt sợi, cùi giả", tooth),
                new(Impression, tooth), new("Mão răng toàn sứ Zirconia", tooth), new(Fitting, tooth), new(Review, tooth)
            ]
        };
    private static Session OpenPulp(int day, string tooth, Money[]? money) => new(day,
        [Do("Mở tủy giảm đau", $"Gây tê, đặt đê, mở tủy răng {tooth}, lấy tủy buồng, băng thuốc."), Do("Trám tạm", "Trám kín xoang mở tủy bằng vật liệu tạm.")], money, Pulpitis);
    private static Session FillCanals(int day, Money[]? money, int? at = null) => new(day,
        [Do("Điều trị tủy răng hàm lớn", "Tạo hình 4 ống tủy bằng trâm máy, bơm rửa NaOCl, trám bít Gutta-percha, phim kiểm tra đủ chiều dài.")], money, At: at);
    private static Session PostAndImpression(int day, string tooth, string shade, Money[]? money) => new(day,
        [Do("Chốt sợi, cùi giả", "Đặt chốt sợi, tái tạo cùi composite, mài cùi."), Do(Impression, "Lấy dấu silicone 2 hàm, so màu, gắn răng tạm.", new Lab("LW-02", tooth, Shade: shade))], money);
    private static Session FitCrown(int day, string crown, Money[]? money, int? at = null) => new(day,
        [Do(crown, "Mão khít sát, tiếp xúc bên và khớp cắn tốt, màu hài hòa."), Do(Fitting, "Gắn mão bằng xi măng resin, lấy sạch xi măng dư.", deliver: true)], money, At: at);
    private static Session CheckUp(int day, string note, Money[]? money = null, int? at = null) => new(day, [Do(Review, note)], money, At: at);

    private static Case PremolarRootCanal(string patient, string dentist, int day, string tooth, Session[] sessions, bool close) =>
        new(patient, dentist, day, "Đau buốt kéo dài khi uống nóng lạnh, đêm qua mất ngủ vì đau.",
            [new(tooth, "Lỗ sâu mặt bên xa sát tủy, thử lạnh đau kéo dài trên 30 giây", "Viêm tủy răng", "O, D")],
            "Không nhai bên răng đang điều trị, đến đúng hẹn để hoàn tất ống tủy.")
        {
            Close = close, Sessions = sessions,
            Films = [new(Periapical, tooth, "Đánh giá buồng tủy và vùng chóp", "Lỗ sâu sát buồng tủy, vùng chóp bình thường.", "Viêm tủy không hồi phục, chỉ định điều trị tủy.")],
            Plan = [new("Mở tủy giảm đau", tooth), new("Trám tạm", tooth), new("Điều trị tủy răng hàm nhỏ", tooth), new("Tái tạo cùi răng bằng composite", tooth)]
        };

    // ---- Orthodontics: the whole fee is charged when the braces are bonded and paid off month by month ----

    private static Case Braces(string patient, string dentist, int day, string service, PlanLine[] extra, Session[] sessions) =>
        new(patient, dentist, day, "Răng chen chúc, khó vệ sinh, mong muốn chỉnh đều răng.",
            [new("Toàn hàm", "Chen chúc răng trước 2 hàm, sai khớp cắn hạng I, sức khỏe nha chu tốt", "Hàm răng không đều đặn")],
            "Chải răng sau mỗi bữa ăn, dùng bàn chải kẽ, tránh đồ cứng và dẻo dính, tái khám mỗi 4 tuần.")
        {
            Films =
            [
                new(Panorama, "Toàn hàm", "Khảo sát trước chỉnh nha", "Đủ mầm răng, không có răng ngầm cản trở, xương ổ răng bình thường.", "Đủ điều kiện chỉnh nha."),
                new(Cephalometric, "Sọ nghiêng", "Phân tích tương quan xương hàm", "ANB 3 độ, tương quan xương hạng I.", "Chỉnh nha không cần phẫu thuật.")
            ],
            Plan = [new(Scale), new(service), .. extra, new("Tháo mắc cài và làm sạch keo sau niềng"), new("Hàm duy trì sau niềng", "Hai hàm", 2)],
            Sessions = sessions
        };
    private static Session Adjust(int day, string note, Money[]? money) => new(day, [Extra(Tighten, note)], money);

    // ---- All stories ----

    private static IEnumerable<Case> Cases() => [.. MainBranchCases(), .. SecondBranchCases(), .. RoutineCases()];

    // The everyday work that fills the calendar: one or two short treatments per patient, spread over the whole period.
    private static IEnumerable<Case> RoutineCases()
    {
        string[] mainDentists = ["owner.demo", "dentist2.demo", "dual.demo", "dentist.demo"];
        string[] secondDentists = ["dentist.b2.demo", "dentist.b.demo"];
        string[] molars = ["16", "27", "36", "47", "26", "37", "46", "17"];
        for (var index = 0; index < RoutinePatients.Length; index++)
        {
            var name = RoutinePatients[index].Name;
            var dentist = index % 3 == 2 ? secondDentists[index / 3 % 2] : mainDentists[index % 4];
            var day = -145 + index * 4;
            var tooth = molars[index % molars.Length];
            var method = index % 2 == 0 ? Cash : Transfer;
            yield return (index % 6) switch
            {
                0 => Scaling(name, dentist, day, method: method),
                1 => Filling(name, dentist, day, tooth, "O", method: method),
                2 => Scaling(name, dentist, day, method: method),
                3 => Cervical(name, dentist, day, "24, 34"),
                4 => index > 30 ? Scaling(name, dentist, day, method: method) : Extraction(name, dentist, day, tooth, index % 12 == 4 ? AfterExtraction : AfterExtractionGentle),
                _ => Filling(name, dentist, day, $"{tooth}, 15", "O, D", method: method)
            };
            // Half of them come back for something else, never in the same month.
            if (index % 2 == 0 && day < -45)
                yield return index % 4 == 0 ? Filling(name, dentist, day + 42, "14", "O", method: method) : Scaling(name, dentist, day + 40, method: method);
        }
    }

    private static IEnumerable<Case> MainBranchCases() =>
    [
        // Linked to patient.demo: one finished dossier and a crown that is at the lab.
        Filling("Nguyễn Văn An", "dentist.demo", -88, "16, 26", "O"),
        MolarRootCanalAndCrown("Nguyễn Văn An", "dentist.demo", -26, "46",
        [
            OpenPulp(-26, "46", Part(150_000)), FillCanals(-19, Full(Transfer)), PostAndImpression(-6, "46", "A2", Deposit(4_000_000)),
            FitCrown(2, "Mão răng toàn sứ Zirconia", Full(Transfer)), CheckUp(12, "Mão ổn định.")
        ], close: false),

        // Linked to patient2.demo: periodontal treatment with a coming review.
        Scaling("Trần Thị Bình", "dentist.demo", -148),
        new("Trần Thị Bình", "dentist.demo", -45, "Nướu sưng, chảy máu tự nhiên, vài răng thấy dài ra.",
            [new("16, 17, 26, 27", "Túi nha chu 4-5 mm, chảy máu khi thăm, lung lay độ 1", "Viêm nha chu"), new("Toàn hàm", "Vôi răng dưới nướu nhiều", "Răng bám vôi/cao")],
            "Dùng bàn chải kẽ mỗi ngày, kiểm soát huyết áp, duy trì nha chu mỗi 3 tháng.")
        {
            Films = [new(Panorama, "Toàn hàm", "Đánh giá tiêu xương", "Tiêu xương ngang nhẹ vùng răng cối hàm trên.", "Viêm nha chu mạn mức độ trung bình.")],
            Plan = [new("Cạo vôi răng nhiều"), new("Nạo túi nha chu (túi không quá 5 mm)", "16, 17, 26, 27", 4), new("Bơm rửa, đặt thuốc túi nha chu", "16, 17, 26, 27", 4), new(Review)],
            Sessions =
            [
                new(-45, [Do("Cạo vôi răng nhiều", "Lấy vôi trên và dưới nướu toàn hàm.")], Full(), Periodontal),
                new(-38, [Do("Nạo túi nha chu (túi không quá 5 mm)", "Gây tê, nạo túi kín 4 vị trí, xử lý mặt chân răng.")], Part(1_000_000, Transfer)),
                new(-28, [Do("Bơm rửa, đặt thuốc túi nha chu", "Túi còn 3 mm, bơm rửa Chlorhexidine, đặt gel kháng sinh.")], Full()),
                CheckUp(4, "Túi nha chu 2-3 mm, hết chảy máu.")
            ]
        },

        // A complete implant: placement, healing, abutment, crown.
        new("Phan Văn Dũng", "owner.demo", -146, "Mất răng hàm dưới bên trái hơn một năm, ăn nhai khó.",
            [new("36", "Mất răng 36, sống hàm rộng 7 mm, niêm mạc lành", "Mất răng"), new("Toàn hàm", "Vôi răng độ 1", "Răng bám vôi/cao")],
            "Kiểm soát đường huyết trước phẫu thuật (HbA1c dưới 7%), không hút thuốc.")
        {
            Notes = "HbA1c gần nhất 6,6%, đủ điều kiện phẫu thuật.", Close = true,
            Films = [new(ConeBeam, "Vùng răng 36", "Đo kích thước xương trước cấy ghép", "Xương rộng 7,2 mm, cao 12 mm tới ống thần kinh răng dưới, mật độ D2.", "Đủ xương đặt trụ 4.3 x 10 mm, ghép thêm xương mặt ngoài.")],
            Plan =
            [
                new(Scale), new("Cắm trụ Implant (ca đơn giản)", "36"), new("Ghép xương nhân tạo ổ răng đơn giản", "36"), new(Stitches, "36"),
                new("Abutment Implant", "36"), new(Impression, "36"), new("Mão răng trên Implant", "36"), new(Fitting, "36"), new(Review, "36")
            ],
            Sessions =
            [
                new(-146, [Do(Scale, "Làm sạch 2 hàm trước phẫu thuật.")], Deposit(10_000_000)),
                new(-138, [Do("Cắm trụ Implant (ca đơn giản)", "Đặt trụ 4.3 x 10 mm, lực 35 Ncm, gắn trụ lành thương."), Do("Ghép xương nhân tạo ổ răng đơn giản", "Ghép 0,5 g xương, phủ màng collagen, khâu kín.")], Part(8_000_000, Transfer), AfterImplant),
                new(-128, [Do(Stitches, "Cắt chỉ, nướu lành tốt.")]),
                new(-42, [Do("Abutment Implant", "Trụ tích hợp xương tốt, gắn abutment, siết 30 Ncm."), Do(Impression, "Lấy dấu khay hở, so màu A3.", new Lab("LW-03", "36", Shade: "A3", Days: 7))], Part(5_000_000, Transfer)),
                FitCrown(-28, "Mão răng trên Implant", Full(Transfer)),
                CheckUp(-14, "Mão vững, nướu quanh implant khỏe, không đau khi nhai.")
            ]
        },

        new("Hồ Thị Kim Oanh", "owner.demo", -97, "Mất một răng hàm dưới bên phải, muốn làm cầu răng.",
            [new("46", "Mất răng 46, răng 45 và 47 vững, không sâu", "Mất răng")],
            "Dùng chỉ tơ nha khoa dưới nhịp cầu mỗi ngày.")
        {
            Close = true, Films = [new(Periapical, "45, 47", "Đánh giá răng trụ", "Răng trụ 45, 47 tủy bình thường, xương nâng đỡ tốt.", "Đủ điều kiện làm trụ cầu 3 đơn vị.")],
            Plan = [new("Tháo mão, phục hình tạm", "45, 47", 2), new(Impression, "45, 46, 47"), new("Cầu răng sứ kim loại", "45, 46, 47", 3), new(Fitting, "45, 46, 47"), new(Review, "45, 46, 47")],
            Sessions =
            [
                new(-92, [Do("Tháo mão, phục hình tạm", "Mài cùi 45, 47, gắn cầu tạm nhựa."), Do(Impression, "Lấy dấu silicone, ghi khớp cắn.", new Lab("LW-04", "45, 46, 47", Shade: "A3.5"))], Deposit(4_000_000, Cash)),
                FitCrown(-82, "Cầu răng sứ kim loại", Full()),
                CheckUp(-72, "Cầu răng vững, vệ sinh dưới nhịp tốt.")
            ]
        },

        // Veneers come back from the lab and are bonded today.
        new("Đinh Quang Vinh", "dentist.demo", -20, "Hai răng cửa xỉn màu và mẻ cạnh, muốn cải thiện thẩm mỹ.",
            [new("11, 21", "Đổi màu mặt ngoài, mẻ men cạnh cắn, tủy sống", "Răng bị nhiễm màu, ố", "B")],
            "Không cắn vật cứng bằng răng cửa, dùng máng bảo vệ nếu nghiến răng.")
        {
            Plan =
            [
                new(Scale), new("Mặt dán sứ Veneer", "11, 21", 2, 10, "Ưu đãi khách hàng doanh nghiệp liên kết"), new(Impression, "11, 21"), new(Fitting, "11, 21"), new(Review, "11, 21")
            ],
            Sessions =
            [
                new(-20, [Do(Scale, "Làm sạch, đánh bóng, chụp ảnh thiết kế nụ cười.")], Full(Transfer)),
                new(-13, [Do(Impression, "Mài 0,5 mm mặt ngoài, lấy dấu kỹ thuật số, gắn veneer tạm.", new Lab("LW-06", "11, 21", Shade: "BL3", Days: 7))], Deposit(9_000_000)),
                new(0, [Do("Mặt dán sứ Veneer", "Thử màu, dán 2 veneer bằng xi măng resin."), Do(Fitting, "Lấy sạch xi măng, kiểm tra khớp cắn.", deliver: true)], Full(Transfer), At: 15 * 60),
                CheckUp(8, "Bờ veneer khít.")
            ]
        },

        Braces("Vũ Ngọc Hân", "dentist2.demo", -147, "Niềng răng mắc cài kim loại (ca đơn giản)", [],
        [
            new(-147, [Do(Scale, "Làm sạch trước khi gắn mắc cài.")], Full()),
            new(-138, [Do("Niềng răng mắc cài kim loại (ca đơn giản)", "Gắn mắc cài 2 hàm, dây NiTi 0.014.")], Part(10_000_000, Transfer)),
            Adjust(-110, "Thay dây NiTi 0.016, thay thun.", Part(3_000_000)), Adjust(-82, "Dây NiTi 0.016 x 0.022, răng cửa dưới đã giãn đều.", Part(3_000_000)),
            Adjust(-54, "Chuyển dây thép 0.016 x 0.022, kéo thun chuỗi.", Part(3_000_000, Transfer)), Adjust(-26, "Đóng khoảng, chỉnh đường giữa.", Part(3_000_000)),
            Adjust(3, "Kiểm tra đóng khoảng.", Part(3_000_000))
        ]),

        // Deposit taken, treatment starts in a few days.
        Braces("Lý Gia Hưng", "dentist2.demo", -9, "Niềng răng mắc cài kim loại (ca đơn giản)", [],
        [
            new(-9, [Do(Scale, "Làm sạch, lấy dấu nghiên cứu.")], [.. Full(), .. Deposit(5_000_000)]),
            new(5, [Do("Niềng răng mắc cài kim loại (ca đơn giản)", "Gắn mắc cài 2 hàm.")], Part(5_000_000))
        ]),

        Braces("Ngô Bảo Trâm", "dentist2.demo", -86, "Niềng răng mắc cài sứ, tự buộc (ca đơn giản)", [new("Cắm Minivis chỉnh nha", "16, 26", 2)],
        [
            new(-86, [Do(Scale, "Làm sạch trước khi gắn mắc cài.")], Full(Transfer)),
            new(-78, [Do("Niềng răng mắc cài sứ, tự buộc (ca đơn giản)", "Gắn mắc cài sứ tự buộc 2 hàm, dây NiTi 0.014.")], Part(15_000_000, Transfer)),
            Adjust(-50, "Thay dây NiTi 0.016, răng đều dần.", Part(5_000_000, Transfer)),
            new(-22, [Do("Cắm Minivis chỉnh nha", "Đặt 2 minivis vùng kẽ răng 15-16 và 25-26, ổn định tốt."), Extra(Tighten, "Kéo lùi khối răng trước từ minivis.")], Part(5_000_000, Transfer)),
            Adjust(7, "Kiểm tra minivis, tăng lực kéo.", Part(5_000_000, Transfer))
        ]),

        // Root canal in progress: the canals are filled today.
        PremolarRootCanal("Cao Thị Phương", "dentist.demo", -9, "25",
        [
            OpenPulp(-9, "25", Full()),
            new(0, [Do("Điều trị tủy răng hàm nhỏ", "Tạo hình 2 ống tủy, bơm rửa, trám bít Gutta-percha.")], Part(1_000_000), At: 9 * 60 + 30),
            new(7, [Do("Tái tạo cùi răng bằng composite", "Tái tạo cùi composite.")], Full())
        ], close: false),
        Filling("Cao Thị Phương", "dentist.demo", -116, "36", "O"),

        // Acrylic denture, sent back to the lab once.
        new("Trịnh Văn Lộc", "owner.demo", -58, "Mất nhiều răng hàm dưới, ăn nhai kém, muốn làm hàm tháo lắp.",
            [new("34, 35, 36, 45, 46", "Mất răng, sống hàm tiêu nhẹ, niêm mạc bình thường", "Mất răng"), new("Hàm dưới", "Sống hàm mất răng tiêu ngang", "Teo sống hàm mất răng")],
            "Tháo hàm khi ngủ, ngâm nước sạch, chải hàm sau mỗi bữa ăn.")
        {
            Close = true, Plan = [new(Impression, "Hàm dưới"), new("Hàm tháo lắp nhựa", "Hàm dưới"), new(Fitting, "Hàm dưới"), new(Review, "Hàm dưới")],
            Sessions =
            [
                new(-54, [Do(Impression, "Lấy dấu alginate, ghi tương quan 2 hàm.", new Lab("LW-05", "34, 35, 36, 45, 46", Jaws: 1, Shade: "A3.5", Rework: "Thử hàm: khớp cắn cao bên phải, yêu cầu mài chỉnh và lên răng lại."))], Deposit(1_500_000, Cash)),
                new(-38, [Do("Hàm tháo lắp nhựa", "Hàm khít, móc giữ tốt sau khi labo chỉnh khớp cắn."), Do(Fitting, "Giao hàm, hướng dẫn tháo lắp và vệ sinh.", deliver: true)], Full()),
                CheckUp(-29, "Mài chỉnh một điểm cấn, bệnh nhân ăn nhai tốt.")
            ]
        },

        new("Mai Thanh Tú", "dentist.demo", -79, "Răng cửa đổi màu xám sau chấn thương nhiều năm trước, thỉnh thoảng đau âm ỉ.",
            [new("11", "Răng sậm màu, thử tủy âm tính, gõ dọc đau nhẹ", "Tủy răng bị hoại tử")],
            "Không cắn vật cứng bằng răng cửa trong thời gian mang răng tạm.")
        {
            Close = true, Films = [new(Periapical, "11", "Đánh giá vùng chóp", "Thấu quang chóp răng 11 đường kính 3 mm.", "Viêm quanh chóp mạn do hoại tử tủy, chỉ định điều trị tủy và bọc mão.")],
            Plan =
            [
                new("Mở tủy giảm đau", "11"), new("Điều trị tủy răng 1 chân", "11"), new("Chốt sợi, cùi giả", "11"), new(Impression, "11"),
                new("Mão răng sứ Titanium", "11"), new(Fitting, "11"), new(Review, "11")
            ],
            Sessions =
            [
                new(-79, [Do("Mở tủy giảm đau", "Mở tủy, lấy mô hoại tử, đặt Calcium hydroxide.")]),
                new(-71, [Do("Điều trị tủy răng 1 chân", "Hết triệu chứng, trám bít ống tủy đủ chiều dài.")], Full()),
                new(-62, [Do("Chốt sợi, cùi giả", "Đặt chốt sợi, tái tạo cùi."), Do(Impression, "Lấy dấu, so màu A2, gắn răng tạm.", new Lab("LW-15", "11", Shade: "A2"))], Part(2_000_000, Transfer)),
                FitCrown(-52, "Mão răng sứ Titanium", Full(Transfer)), CheckUp(-41, "Mão vững, nướu viền hồng, hết đau.")
            ]
        },

        Scaling("Dương Hoài Nam", "dentist.demo", -121),
        LowerWisdom("Dương Hoài Nam", "dentist.demo", -33, "38", Transfer),

        // The lab is late with the metal frame.
        new("Tạ Thị Mai", "owner.demo", -19, "Hàm nhựa cũ lỏng, muốn đổi hàm khung chắc hơn.",
            [new("15, 16, 25, 26", "Mất răng, các răng còn lại vững", "Mất răng"), new("Hàm trên", "Hàm nhựa cũ lỏng, gãy một móc", "Răng giả hư hỏng, lỏng, gãy vỡ, mất")],
            "Tiếp tục dùng hàm cũ trong thời gian chờ, tháo ra khi ngủ.")
        {
            Plan = [new(Impression, "Hàm trên"), new("Hàm tháo lắp khung kim loại", "Hàm trên"), new(Fitting, "Hàm trên"), new(Review, "Hàm trên")],
            Sessions =
            [
                new(-14, [Do(Impression, "Lấy dấu silicone, thiết kế khung, chọn màu răng.", new Lab("LW-11", "15, 16, 25, 26", Jaws: 1, Shade: "A3", Days: 8, Late: true))], Deposit(3_000_000, Cash)),
                new(4, [Do("Hàm tháo lắp khung kim loại", "Thử và chỉnh khung."), Do(Fitting, "Giao hàm.", deliver: true)], Full())
            ]
        },

        Scaling("Lưu Đức Thịnh", "dual.demo", -135, method: Transfer),
        new("Lưu Đức Thịnh", "dual.demo", -64, "Sưng đau nướu hàm dưới bên phải 3 ngày, sốt nhẹ.",
            [new("47", "Nướu phồng phập phều tương ứng răng 47, đau khi gõ, hạch góc hàm nhỏ", "Áp-xe")],
            "Uống thuốc đúng đơn, súc miệng nước muối ấm, quay lại ngay nếu sưng tăng.")
        {
            Close = true, Films = [new(Periapical, "47", "Tìm nguyên nhân áp xe", "Túi nha chu sâu mặt xa răng 47, chóp răng bình thường.", "Áp xe nha chu răng 47, chỉ định rạch dẫn lưu.")],
            Plan = [new("Rạch dẫn lưu áp xe lợi", "47"), new(Review, "47")],
            Sessions = [new(-64, [Do("Rạch dẫn lưu áp xe lợi", "Gây tê, rạch 1 cm, thoát mủ, bơm rửa, đặt gạc dẫn lưu.")], Full(), Abscess), CheckUp(-59, "Hết sưng, nướu lành, hẹn điều trị nha chu duy trì.")]
        },

        // Zirconia bridge, at the lab now.
        new("Đoàn Minh Trí", "dual.demo", -17, "Cầu răng cũ hàm trên bên phải bị hở, giắt thức ăn.",
            [new("14, 15, 16", "Cầu sứ cũ hở bờ, răng 15 mất, trụ 14 và 16 không sâu tái phát", "Răng giả hư hỏng, lỏng, gãy vỡ, mất")],
            "Ăn mềm bên phải khi mang cầu tạm.")
        {
            Films = [new(Periapical, "14, 16", "Đánh giá răng trụ", "Răng trụ đã chữa tủy tốt, không tổn thương chóp.", "Giữ được 2 trụ, làm lại cầu toàn sứ.")],
            Plan = [new("Tháo mão, phục hình tạm", "14, 16", 2), new(Impression, "14, 15, 16"), new("Cầu răng toàn sứ Zirconia", "14, 15, 16", 3, 5, "Khách hàng cũ làm lại phục hình"), new(Fitting, "14, 15, 16"), new(Review, "14, 15, 16")],
            Sessions =
            [
                new(-6, [Do("Tháo mão, phục hình tạm", "Tháo cầu cũ, sửa cùi, gắn cầu tạm."), Do(Impression, "Quét dấu kỹ thuật số, so màu A2.", new Lab("LW-10", "14, 15, 16", Shade: "A2", Days: 7))], Deposit(8_000_000)),
                FitCrown(6, "Cầu răng toàn sứ Zirconia", Full(Transfer))
            ]
        },

        new("Phùng Thị Yến", "dentist.demo", -48, "Đau răng khôn hàm trên bên trái, cắn vào má.",
            [new("28", "Răng khôn mọc chếch ngoài, lợi trùm viêm", "Răng khôn mọc lệch/ngầm")],
            "Không dùng thuốc nhóm Penicillin. Ăn mềm 3 ngày, cắt chỉ sau 7 ngày.")
        {
            Close = true, Films = [new(Panorama, "Toàn hàm", "Đánh giá răng khôn và xoang hàm", "Răng 28 lệch ngoài độ 1, chân xa xoang hàm.", "Chỉ định nhổ và cắt lợi trùm.")],
            Plan = [new("Cắt lợi trùm, tạo hình lợi nhỏ", "28"), new("Nhổ răng khôn hàm trên độ 1-2", "28"), new(Stitches, "28")],
            Sessions =
            [
                new(-48, [Do("Cắt lợi trùm, tạo hình lợi nhỏ", "Cắt bỏ lợi trùm viêm."), Do("Nhổ răng khôn hàm trên độ 1-2", "Nhổ nguyên răng, cầm máu tốt, khâu 2 mũi.")], Full(), AfterExtractionAllergy),
                new(-41, [Do(Stitches, "Cắt chỉ, lành thương tốt.")], Full())
            ]
        },

        ChildPrevention("Nguyễn Minh Khang", "dentist.demo", -30),
        new("Trương Khánh Chi", "dentist.demo", -70, "Trẻ kêu đau răng khi ăn kẹo, đêm ngủ bình thường.",
            [new("54, 64", "Lỗ sâu ngà mặt nhai", "Sâu ngà răng", "O"), new("75", "Lỗ sâu lớn, đau khi thử lạnh kéo dài", "Viêm tủy răng", "O")],
            "Chải răng buổi tối cùng bố mẹ, hạn chế ăn vặt ngọt, tái khám 3 tháng.")
        {
            Close = true, Plan = [new("Trám răng sữa", "54, 64", 2), new("Lấy tủy răng sữa và trám", "75"), new("Bôi fluor"), new(Review)],
            Sessions =
            [
                new(-70, [Do("Trám răng sữa", "Trám GIC răng 54, 64, trẻ hợp tác tốt.")], Full()),
                new(-63, [Do("Lấy tủy răng sữa và trám", "Lấy tủy buồng răng 75, băng thuốc, trám kín.")], Full()),
                new(-49, [Do("Bôi fluor", "Bôi vecni fluor 2 hàm."), Do(Review, "Răng 75 hết đau, ăn nhai bình thường.")], Full(Transfer))
            ]
        },
        new("Bạch Gia Hân", "dentist.demo", -25, "Răng sữa hàm dưới vỡ lớn, sưng nướu tái phát.",
            [new("74", "Thân răng vỡ, lỗ dò mặt ngoài, mầm răng 34 chưa mọc", "Áp xe quanh chóp có lỗ dò")],
            "Giữ vệ sinh khí cụ, tái khám khi răng vĩnh viễn bắt đầu mọc.")
        {
            Close = true, Films = [new(Panorama, "Toàn hàm", "Kiểm tra mầm răng vĩnh viễn", "Mầm răng 34 phát triển bình thường, còn khoảng 2 năm mới mọc.", "Nhổ 74 và giữ khoảng.")],
            Plan = [new("Nhổ răng sữa", "74"), new(Impression, "Hàm dưới"), new("Khí cụ giữ khoảng răng sữa, tiền chỉnh nha", "Hàm dưới"), new(Fitting, "Hàm dưới")],
            Sessions =
            [
                new(-25, [Do("Nhổ răng sữa", "Gây tê bề mặt và tại chỗ, nhổ răng 74, cầm máu tốt.")], Full()),
                new(-18, [Do(Impression, "Lấy dấu làm khí cụ giữ khoảng.", new Lab("LW-17", "75", Jaws: 1))], Part(150_000)),
                new(-9, [Do("Khí cụ giữ khoảng răng sữa, tiền chỉnh nha", "Khí cụ khít, không cấn nướu."), Do(Fitting, "Gắn khí cụ, hướng dẫn phụ huynh.", deliver: true)], Full())
            ]
        },

        // Pulp capping, final filling today.
        Filling("Hà Tuấn Kiệt", "dentist.demo", -103, "26", "O, M"),
        new("Hà Tuấn Kiệt", "dentist.demo", -28, "Ê buốt nhiều khi uống lạnh bên trái, không đau về đêm.",
            [new("36", "Lỗ sâu sâu sát tủy, thử lạnh đau ngắn, gõ không đau", "Sâu ngà răng", "O")],
            "Theo dõi 4 tuần, quay lại ngay nếu đau tự nhiên hoặc đau về đêm.")
        {
            Films = [new(Periapical, "36", "Đánh giá khoảng cách tới tủy", "Lỗ sâu cách tủy dưới 1 mm, chóp bình thường.", "Còn khả năng bảo tồn tủy, che tủy bằng Biodentine.")],
            Plan = [new("Che tủy răng (MTA/Biodentin)", "36"), new("Trám tạm", "36"), new("Trám răng composite", "36")],
            Sessions =
            [
                new(-28, [Do("Che tủy răng (MTA/Biodentin)", "Lấy ngà mủn, đặt Biodentine lên vùng sát tủy."), Do("Trám tạm", "Trám kín tạm theo dõi phản ứng tủy.")], Full()),
                new(0, [Do("Trám răng composite", "Tủy sống bình thường, trám composite vĩnh viễn.")], Full(), At: 11 * 60)
            ],
            Close = true
        },

        Scaling("Lâm Thị Hồng", "dual.demo", -140),
        new("Lâm Thị Hồng", "dual.demo", -85, "Mão sứ cũ răng cửa đen viền nướu, mất thẩm mỹ.",
            [new("21", "Mão sứ kim loại cũ, ánh đen viền cổ, hở bờ nhẹ", "Răng giả hư hỏng, lỏng, gãy vỡ, mất")],
            "Không cắn vật cứng bằng răng cửa.")
        {
            Close = true, Films = [new(Periapical, "21", "Kiểm tra cùi răng trước khi thay mão", "Răng đã chữa tủy tốt, không tổn thương chóp.", "Đủ điều kiện thay mão toàn sứ.")],
            Plan = [new("Tháo mão, phục hình tạm", "21"), new(Impression, "21"), new("Mão răng Emax", "21"), new(Fitting, "21"), new(Review, "21")],
            Sessions =
            [
                new(-85, [Do("Tháo mão, phục hình tạm", "Cắt bỏ mão cũ, gắn răng tạm."), Do(Impression, "Lấy dấu, so màu A1.", new Lab("LW-08", "21", Shade: "A1", Days: 6))], Deposit(4_000_000)),
                FitCrown(-74, "Mão răng Emax", Full(Transfer)), CheckUp(-64, "Viền nướu hồng, bệnh nhân hài lòng.")
            ]
        },

        Filling("Kiều Đình Phong", "dentist.demo", -130, "15", "O, D", method: Transfer),
        new("Kiều Đình Phong", "dentist.demo", -55, "Mỏi hàm buổi sáng, người nhà nghe nghiến răng khi ngủ.",
            [new("Toàn hàm", "Mòn mặt nhai nhiều răng cối, cơ cắn căng khi sờ", "Mòn răng do nghiến")],
            "Đeo máng mỗi đêm, hạn chế cà phê buổi tối, tập thư giãn cơ hàm.")
        {
            Close = true, Plan = [new(Impression, "Hàm trên"), new("Máng chống nghiến răng", "Hàm trên"), new(Fitting, "Hàm trên"), new(Review)],
            Sessions =
            [
                new(-55, [Do(Impression, "Lấy dấu 2 hàm làm máng.", new Lab("LW-13", "", Jaws: 1))], Part(500_000)),
                new(-46, [Do("Máng chống nghiến răng", "Máng cứng 2 mm, tiếp xúc đều."), Do(Fitting, "Giao máng, hướng dẫn sử dụng.", deliver: true)], Full()),
                CheckUp(-31, "Đỡ mỏi hàm, chỉnh nhẹ một điểm chạm sớm.")
            ]
        },

        Scaling("Tôn Nữ Diệu Linh", "dentist.demo", -128, method: Transfer),
        Whitening("Tôn Nữ Diệu Linh", "dentist.demo", -36, 15, "Ưu đãi khách hàng thân thiết"),
        Extraction("Chu Văn Hòa", "dual.demo", -78, "37", AfterExtraction),

        // Still owes part of the fee.
        new("Quách Thị Ngọc", "dentist2.demo", -43, "Khe hở giữa hai răng cửa, thiếu tự tin khi cười.",
            [new("11, 21", "Khe thưa 2 mm giữa hai răng cửa, phanh môi bám bình thường", "Răng mọc thưa")],
            "Hạn chế cà phê, trà đậm trong 1 tuần đầu.")
        {
            Close = true, Plan = [new("Đóng khe thưa bằng composite", "11, 21"), new("Trám composite thẩm mỹ răng trước", "12")],
            Sessions = [new(-43, [Do("Đóng khe thưa bằng composite", "Đắp composite 2 mặt gần, đánh bóng."), Do("Trám composite thẩm mỹ răng trước", "Chỉnh cạnh cắn răng 12 cân xứng.")], Part(1_500_000))]
        },
        Scaling("Quách Thị Ngọc", "dentist2.demo", -99),

        Scaling("Thái Bá Long", "dentist.demo", -118),
        new("Thái Bá Long", "dentist.demo", -15, "Mão răng hàm bị rơi khi đang ăn, mang theo mão.",
            [new("26", "Mão sứ còn nguyên, cùi răng tốt, không sâu tái phát", "Răng giả hư hỏng, lỏng, gãy vỡ, mất")],
            "Tránh nhai đồ dẻo dính bên trái 24 giờ.")
        {
            Close = true, Plan = [new("Gắn lại mão sứ, cầu răng", "26")],
            Sessions = [new(-15, [Do("Gắn lại mão sứ, cầu răng", "Làm sạch lòng mão, gắn lại bằng xi măng resin.")], Full())]
        },

        // Stopped after the first session.
        new("Vương Thị Thanh", "owner.demo", -112, "Đau răng hàm dưới bên trái khi nhai.",
            [new("37", "Lỗ sâu lớn, gõ dọc đau, nướu bình thường", "Viêm quanh chóp răng", "O")],
            "Cần hoàn tất điều trị tủy để tránh tái viêm.")
        {
            Films = [new(Periapical, "37", "Đánh giá vùng chóp", "Thấu quang nhỏ chóp chân xa.", "Viêm quanh chóp mạn, chỉ định điều trị tủy.")],
            Plan = [new("Mở tủy giảm đau", "37"), new("Trám tạm", "37"), new("Điều trị tủy răng hàm lớn", "37"), new("Mão răng sứ kim loại", "37")],
            Sessions = [new(-112, [Do("Mở tủy giảm đau", "Mở tủy, bơm rửa, băng thuốc."), Do("Trám tạm", "Trám kín tạm.")], Full())],
            StopReason = "Bệnh nhân chuyển công tác vào TP. Hồ Chí Minh, xin dừng và điều trị tiếp tại nơi ở mới."
        },

        Scaling("Nghiêm Xuân Sơn", "dentist.demo", -144),
        // Paid a deposit and never came back.
        new("Nghiêm Xuân Sơn", "dentist.demo", -82, "Mất răng hàm dưới bên phải, hỏi về cấy ghép Implant.",
            [new("46", "Mất răng 46, xương đủ chiều rộng", "Mất răng")], "Đến đúng hẹn phẫu thuật, ăn no trước khi đến.")
        {
            Films = [new(ConeBeam, "Vùng răng 46", "Đo kích thước xương", "Xương rộng 7 mm, cao 13 mm.", "Đủ điều kiện đặt trụ.")],
            Plan = [new("Cắm trụ Implant (ca đơn giản)", "46"), new(Stitches, "46"), new("Abutment Implant", "46"), new("Mão răng trên Implant", "46")],
            Sessions = [new(-82, [], Deposit(2_000_000)), new(-72, [], Missed: "Không đến phẫu thuật, gọi nhiều lần không liên lạc được.")],
            DeleteReason = "Bệnh nhân không đến phẫu thuật và không liên lạc được sau 30 ngày, giữ cọc theo thỏa thuận.", DeleteDay = -40
        },

        Filling("Đào Thị Thu Hiền", "dentist.demo", -109, "14", "O, M", method: Transfer),
        Cervical("Đào Thị Thu Hiền", "dentist.demo", -16, "34, 35, 44"),
        Scaling("Mạc Văn Khải", "dual.demo", -106),
        Scaling("Phí Ngọc Ánh", "dentist.demo", -123),
        new("Phí Ngọc Ánh", "dentist.demo", -39, "Khớp hàm kêu, hàm dưới đưa ra trước, muốn chỉnh khuôn mặt.",
            [new("Hàm dưới", "Cắn ngược vùng răng trước, hàm dưới nhô, khớp thái dương hàm kêu nhẹ", "Lệch lạc xương hàm")],
            "Mang theo phim và kết quả khám khi đến bệnh viện.")
        {
            Films = [new(Cephalometric, "Sọ nghiêng", "Phân tích tương quan xương hàm", "ANB -4 độ, hàm dưới quá phát.", "Sai hình xương hạng III, cần đánh giá phẫu thuật chỉnh hàm.")],
            Referral = "Khoa Răng Hàm Mặt, bệnh viện tuyến thành phố - đánh giá phẫu thuật chỉnh hàm"
        },
        Filling("Tống Duy Mạnh", "dentist.demo", -91, "47", "O"),
        new("Tống Duy Mạnh", "dentist.demo", -11, "Loét trong môi dưới 4 ngày, đau khi ăn.",
            [new("Niêm mạc môi dưới", "Một vết loét tròn 4 mm, bờ đỏ, đáy vàng", "Nhiệt miệng (loét áp-tơ)")], "Uống đủ nước, tránh đồ cay nóng, ngủ đủ giấc.") { Rx = Ulcer },
        Scaling("Đàm Vĩnh Phát", "owner.demo", -125, method: Transfer),
        new("Đàm Vĩnh Phát", "owner.demo", -37, "Răng cửa dưới lung lay nhẹ, hỏi về phương án điều trị.",
            [new("31, 41", "Tụt nướu 2 mm, lung lay độ 1, không đau", "Tụt lợi (co nướu)")], "Chải răng nhẹ, dùng chỉ nha khoa, chưa cần can thiệp.")
        { ReturnNeed = "Tái khám sau 3 tháng để đo lại túi nha chu và độ lung lay." },

        // Today's new patients of dentist.demo.
        Filling("Đàm Vĩnh Phát", "dentist.demo", 0, "17", "O", at: 8 * 60),
        Scaling("Mạc Văn Khải", "dentist.demo", 0, at: 13 * 60 + 30),
        Filling("Tống Duy Mạnh", "dentist.demo", 0, "46", "O, B", at: 17 * 60),
        Scaling("Thái Bá Long", "dentist.demo", 0, at: 18 * 60 + 30),
    ];

    private static IEnumerable<Case> SecondBranchCases() =>
    [
        new("Lại Thị Hương", "dentist.b.demo", -72, "Nướu chảy máu, răng hàm thấy yếu khi nhai.",
            [new("36, 37", "Túi nha chu 5 mm, chảy máu khi thăm", "Viêm nha chu"), new("Toàn hàm", "Vôi răng dưới nướu", "Răng bám vôi/cao")],
            "Dùng bàn chải kẽ, kiểm soát huyết áp, duy trì nha chu mỗi 3 tháng.")
        {
            Close = true, Films = [new(Panorama, "Toàn hàm", "Đánh giá tiêu xương", "Tiêu xương ngang nhẹ vùng răng cối dưới.", "Viêm nha chu mạn khu trú.")],
            Plan = [new("Cạo vôi răng nhiều"), new("Nạo túi nha chu (túi không quá 5 mm)", "36, 37", 2), new("Bơm rửa, đặt thuốc túi nha chu", "36, 37", 2), new(Review)],
            Sessions =
            [
                new(-72, [Do("Cạo vôi răng nhiều", "Lấy vôi trên và dưới nướu.")], Full(), Periodontal),
                new(-65, [Do("Nạo túi nha chu (túi không quá 5 mm)", "Nạo túi kín 2 vị trí.")], Full()),
                new(-56, [Do("Bơm rửa, đặt thuốc túi nha chu", "Túi còn 3 mm, đặt gel kháng sinh."), Do(Review, "Nướu săn chắc hơn.")], Full())
            ]
        },

        // Implant waiting for bone healing.
        Scaling("Bành Thế Vũ", "dentist.b.demo", -98),
        new("Bành Thế Vũ", "dentist.b.demo", -49, "Mất răng hàm nhỏ do tai nạn, muốn trồng răng cố định.",
            [new("24", "Mất răng 24, sống hàm đủ rộng", "Mất răng")], "Ăn mềm bên đối diện 2 tuần, không hút thuốc.")
        {
            Films = [new(ConeBeam, "Vùng răng 24", "Đo kích thước xương trước cấy ghép", "Xương rộng 6,8 mm, cao 13 mm tới đáy xoang.", "Đủ điều kiện đặt trụ 3.5 x 10 mm.")],
            Plan =
            [
                new("Cắm trụ Implant (ca đơn giản)", "24"), new(Stitches, "24"), new("Abutment Implant", "24"), new(Impression, "24"),
                new("Mão răng trên Implant", "24"), new(Fitting, "24"), new(Review, "24")
            ],
            Sessions =
            [
                new(-49, [], Deposit(7_000_000)),
                new(-42, [Do("Cắm trụ Implant (ca đơn giản)", "Đặt trụ 3.5 x 10 mm, lực 35 Ncm.")], Part(7_000_000, Transfer), AfterImplant),
                new(-32, [Do(Stitches, "Cắt chỉ, nướu lành tốt.")], Full()),
                new(25, [Do("Abutment Implant", "Gắn abutment.")], Part(6_500_000, Transfer))
            ]
        },

        MolarRootCanalAndCrown("Triệu Mỹ Dung", "dentist.b.demo", -126, "36",
        [
            OpenPulp(-126, "36", Full()), FillCanals(-118, Full(Transfer)), PostAndImpression(-108, "36", "A3", Part(2_000_000)),
            FitCrown(-97, "Mão răng toàn sứ Zirconia", Full(Transfer)), CheckUp(-86, "Mão vững, ăn nhai bình thường.")
        ], close: true),

        new("Khổng Văn Bắc", "dentist.b.demo", -63, "Mất nhiều răng hàm trên, muốn hàm tháo lắp nhẹ, không móc kim loại.",
            [new("14, 15, 24, 25, 26", "Mất răng, niêm mạc lành", "Mất răng")], "Tháo hàm khi ngủ, ngâm nước sạch, không dùng nước nóng.")
        {
            Close = true, Plan = [new(Impression, "Hàm trên"), new("Hàm tháo lắp nền nhựa dẻo", "Hàm trên"), new(Fitting, "Hàm trên"), new(Review, "Hàm trên")],
            Sessions =
            [
                new(-63, [Do(Impression, "Lấy dấu, ghi khớp cắn.", new Lab("LW-12", "14, 15, 24, 25, 26", Jaws: 1, Shade: "A3.5", Days: 7))], Deposit(2_500_000, Cash)),
                new(-52, [Do("Hàm tháo lắp nền nhựa dẻo", "Hàm khít, nền ôm tốt."), Do(Fitting, "Giao hàm, hướng dẫn vệ sinh.", deliver: true)], Full()),
                CheckUp(-43, "Mài chỉnh điểm cấn vùng răng 26.")
            ]
        },

        Braces("Doãn Thị Lệ", "dentist.b2.demo", -133, "Niềng răng mắc cài kim loại (ca đơn giản)", [],
        [
            new(-133, [Do(Scale, "Làm sạch trước khi gắn mắc cài.")], Full()),
            new(-125, [Do("Niềng răng mắc cài kim loại (ca đơn giản)", "Gắn mắc cài 2 hàm, dây NiTi 0.014.")], Part(12_000_000, Transfer)),
            Adjust(-97, "Thay dây NiTi 0.016.", Part(4_000_000, Transfer)), Adjust(-69, "Dây NiTi 0.016 x 0.022.", Part(4_000_000, Transfer)),
            Adjust(-41, "Dây thép, kéo thun chuỗi.", Part(4_000_000, Transfer)), Adjust(-13, "Chỉnh chi tiết răng nanh.", Part(4_000_000, Transfer)),
            Adjust(12, "Kiểm tra đóng khoảng.", Part(4_000_000, Transfer))
        ]),

        ChildPrevention("Phạm Gia Phúc", "dentist.b.demo", -27),
        LowerWisdom("Thạch Minh Quân", "dentist.b2.demo", -23, "48"),

        // Denture delivered today.
        new("Viên Thị Cúc", "dentist.b.demo", -14, "Mất răng hàm dưới hai bên, ăn nhai khó.",
            [new("36, 37, 46, 47", "Mất răng, sống hàm còn tốt", "Mất răng")], "Tập ăn mềm vài ngày đầu, tháo hàm khi ngủ.")
        {
            Plan = [new(Impression, "Hàm dưới"), new("Hàm tháo lắp nhựa", "Hàm dưới"), new(Fitting, "Hàm dưới"), new(Review, "Hàm dưới")],
            Sessions =
            [
                new(-11, [Do(Impression, "Lấy dấu alginate, ghi khớp cắn.", new Lab("LW-05", "36, 37, 46, 47", Jaws: 1, Shade: "A3"))], Deposit(1_500_000, Cash)),
                new(0, [Do("Hàm tháo lắp nhựa", "Hàm khít, nhai cân 2 bên."), Do(Fitting, "Giao hàm, hướng dẫn tháo lắp.", deliver: true)], Full(), At: 13 * 60 + 30),
                CheckUp(7, "Kiểm tra điểm cấn.")
            ]
        },

        // Crown finished, part of the fee still open.
        Scaling("Âu Văn Hải", "dentist.b.demo", -108),
        new("Âu Văn Hải", "dentist.b.demo", -35, "Răng hàm đã chữa tủy bị vỡ một góc khi ăn.",
            [new("46", "Vỡ múi ngoài xa, răng đã chữa tủy, không đau", "Răng bị mẻ, vỡ", "B, D")], "Không nhai đồ cứng khi mang răng tạm.")
        {
            Films = [new(Periapical, "46", "Kiểm tra chất lượng trám bít ống tủy", "Ống tủy trám đủ chiều dài, chóp bình thường.", "Đủ điều kiện đặt chốt và bọc mão.")],
            Plan = [new("Chốt sợi, cùi giả", "46"), new(Impression, "46"), new("Mão răng sứ kim loại", "46"), new(Fitting, "46"), new(Review, "46")],
            Sessions =
            [
                new(-35, [Do("Chốt sợi, cùi giả", "Đặt chốt sợi, tái tạo cùi."), Do(Impression, "Lấy dấu, gắn răng tạm.", new Lab("LW-01", "46", Shade: "A3"))], Part(1_650_000)),
                FitCrown(-24, "Mão răng sứ kim loại", Part(1_500_000)),
                CheckUp(9, "Kiểm tra khớp cắn.", Full())
            ]
        },

        Extraction("Giang Thị Tuyết", "dentist.b.demo", -53, "27", AfterExtractionGentle),
        Scaling("Lê Minh Châu", "dentist.b.demo", -93, method: Transfer),
        new("Lê Minh Châu", "dentist.b.demo", -29, "Muốn tẩy trắng răng tại nhà trước dịp Tết.",
            [new("Toàn hàm", "Răng màu A3, không sâu, nướu khỏe", "Răng bị nhiễm màu, ố")], "Đeo máng 4 giờ mỗi đêm trong 10 ngày, ngưng nếu ê buốt nhiều.")
        {
            Close = true, Plan = [new(Impression, "Hai hàm"), new("Tẩy trắng răng tại nhà"), new(Fitting, "Hai hàm"), new(Review)],
            Sessions =
            [
                new(-29, [Do(Impression, "Lấy dấu 2 hàm làm máng tẩy.", new Lab("LW-14", "", Jaws: 2, Days: 2))], Full()),
                new(-24, [Do("Tẩy trắng răng tại nhà", "Giao 4 ống thuốc tẩy, hướng dẫn cách dùng."), Do(Fitting, "Giao máng tẩy, kiểm tra độ khít.", deliver: true)], Full(Transfer)),
                CheckUp(-12, "Răng đạt màu A1, ê buốt nhẹ đã hết.")
            ]
        },

        // Root canal and crown just started.
        Scaling("Hứa Quốc Bảo", "dentist.b.demo", -105),
        MolarRootCanalAndCrown("Hứa Quốc Bảo", "dentist.b.demo", -8, "26",
        [
            OpenPulp(-8, "26", Full()), FillCanals(0, Part(1_500_000), at: 10 * 60 + 15), PostAndImpression(8, "26", "A2", Deposit(3_000_000))
        ], close: false),

        Scaling("Nhan Thị Quỳnh", "dentist.b2.demo", -115),
        Filling("Nhan Thị Quỳnh", "dentist.b2.demo", -40, "16", "O", method: Transfer),
        Extraction("Cù Đức Trọng", "dentist.b.demo", -90, "17", AfterExtraction),
        Scaling("Phạm Thùy Dương", "dentist.b2.demo", -122),
        new("Phạm Thùy Dương", "dentist.b2.demo", -17, "Muốn đính đá lên răng nanh.",
            [new("13", "Men răng nguyên vẹn, nướu khỏe", "Răng bị nhiễm màu, ố")], "Không cạy viên đá, chải răng nhẹ vùng đính đá.")
        {
            Close = true, Plan = [new("Đính đá lên răng", "13")],
            Sessions = [new(-17, [Do("Đính đá lên răng", "Etching, dán 1 viên đá bằng composite lỏng.")], Full(Transfer))]
        },

        // Today's new patients of dentist.b.demo.
        Filling("Triệu Mỹ Dung", "dentist.b.demo", 0, "45", "O", at: 8 * 60 + 30),
        Filling("Nhan Thị Quỳnh", "dentist.b.demo", 0, "37", "O", at: 15 * 60),
        Scaling("Phạm Thùy Dương", "dentist.b.demo", 0, at: 17 * 60),
    ];
}
