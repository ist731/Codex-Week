import AppKit
import UniformTypeIdentifiers

struct ActivityPage {
    var mode: Int, anchor: Date, columns: Int, rows: Int, offset: Int
    var edges: [Date], cells: [Usage]
    init(_ book: UsageBook, _ unit: Int, _ focus: Date) {
        mode = unit; anchor = focus
        let cal = Clock.calendar
        let year = Clock.floor(focus,4)
        let jan4 = Clock.step(year,1,3)
        var start: Date
        let count: Int
        switch unit {
        case 0: start = Clock.floor(focus,1); count = 24
        case 1:
            start = Clock.floor(focus,3)
            count = cal.range(of: .day, in: .month, for: start)!.count
        case 2:
            start = Clock.floor(jan4,2)
            count = Int(Clock.floor(Clock.step(jan4,4,1),2).timeIntervalSince(start)/604800)
        case 3: start = year; count = 12
        default: start = Clock.step(year,4,-4); count = 5
        }
        columns = [12,7,13,6,5][unit]
        offset = unit == 1 ? (cal.component(.weekday,from:start)+5)%7 : 0
        rows = (count+offset+columns-1)/columns
        let dates = (0...count).map { Clock.step(start,unit,$0) }
        edges = dates
        cells = (0..<count).map { book.sum(dates[$0],dates[$0+1],unit==0) }
    }
    static func label(_ start: Date, _ end: Date, _ mode: Int) -> String {
        let last = end.addingTimeInterval(-1)
        if mode == 0 {
            if Clock.floor(start,1) != Clock.floor(last,1) {
                return Clock.date(start,"dd.MM HH:mm")+" – "+Clock.date(end,"dd.MM HH:mm")
            }
            return Clock.date(start,"d MMM · HH:mm")+"–"+(Clock.floor(end,1)==end ? "24:00" : Clock.date(end,"HH:mm"))
        }
        if mode == 4 {
            if Clock.floor(last,4) == start { return Clock.date(start,"yyyy") }
            return Clock.date(start,"yyyy")+" – "+Clock.date(last,"yyyy")
        }
        if mode == 3 && Clock.step(start,3,1) == end { return Clock.date(start,"LLLL yyyy").capitalized }
        if mode == 1 && Clock.step(start,1,1) == end { return Clock.date(start,"EEE, d MMMM yyyy").prefixCapitalized }
        let fmt = Clock.floor(start,4)==Clock.floor(last,4) ? "d MMM" : "d MMM yy"
        return Clock.date(start,fmt)+" – "+Clock.date(last,"d MMM yyyy")
    }
    static func csv(_ book: UsageBook, _ start: Date, _ end: Date, _ unit: Int) -> String {
        var csv = "\u{feff}Начало;Конец (не включая);Токены;Токены профиля за дни;Токены локально;Вход;Из них из кеша;Выход;Из них рассуждения;События расхода;Активно (ч:мм:сс);Активно (мс);Лимит 5 ч (п.п., оценка);Лимит недели (п.п., оценка);Отметка сброса;Источник отметки\r\n"
        func row(_ a: String, _ b: String, _ u: Usage) {
            var fields = [a,b,u.tokens.map { String($0) } ?? "",u.account.map { String($0) } ?? ""]
            for n in [u.local,u.input,u.cached,u.output,u.reasoning,Int64(u.calls)] { fields.append(u.calls>0 ? String(n) : "") }
            fields.append(u.millis>0 ? u.duration : "")
            fields.append(u.millis>0 ? String(u.millis) : "")
            for p in [u.five,u.week] { fields.append(p.map(Usage.decimal) ?? "") }
            fields.append(u.reset.map { Clock.date($0,"yyyy-MM-dd HH:mm:ss") } ?? "")
            fields.append(u.reset == nil ? "" : (u.confirmed ? "Codex Week" : "По замерам"))
            csv += fields.joined(separator:";") + "\r\n"
        }
        let detail = Clock.step(start,unit,1) == end ? [0,0,1,1,3][unit] : unit
        let dateFormat = DateFormatter()
        dateFormat.locale = Locale(identifier:"en_US_POSIX")
        dateFormat.timeZone = Clock.calendar.timeZone
        dateFormat.dateFormat = "yyyy-MM-dd HH:mm"
        var a = start
        while a < end {
            let b = min(end,Clock.step(a,detail,1))
            row(dateFormat.string(from:a),dateFormat.string(from:b),book.sum(a,b,detail==0))
            a = b
        }
        row("Итого","",book.sum(start,end,unit==0))
        return csv
    }
}

private extension String {
    var prefixCapitalized: String { prefix(1).uppercased() + dropFirst() }
}

class Dashboard: NSView {
    override var isFlipped: Bool { true }
    let card = NSColor.labelColor.withAlphaComponent(0.065)
    let track = NSColor.labelColor.withAlphaComponent(0.075)
    let ink = NSColor.labelColor
    let muted = NSColor.secondaryLabelColor
    let accent = NSColor.controlAccentColor
    func rect(_ frame: NSRect, _ color: NSColor, _ radius: CGFloat, outline: Bool = false) {
        let p = NSBezierPath(roundedRect:frame,xRadius:radius,yRadius:radius)
        if outline { color.setStroke(); p.lineWidth = 1.5; p.stroke() }
        else { color.setFill(); p.fill() }
    }
    func label(_ text: String, _ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat,
               _ color: NSColor, _ size: CGFloat = 11, _ strong: Bool = false, _ align: NSTextAlignment = .left) {
        let font = NSFont.systemFont(ofSize:size,weight:strong ? .semibold : .regular)
        let para = NSMutableParagraphStyle()
        para.alignment = align
        para.lineBreakMode = .byTruncatingTail
        let attr: [NSAttributedString.Key:Any] = [.font:font,.foregroundColor:color,.paragraphStyle:para]
        let height = ceil(font.ascender-font.descender+font.leading)
        (text as NSString).draw(in:NSRect(x:x,y:y+(h-height)/2,width:w,height:height+1),withAttributes:attr)
    }
}

final class LimitCard: Dashboard {
    var windowValue: Window?
    var name = ""
    var balance: String?
    override func draw(_ dirtyRect: NSRect) {
        rect(bounds,card,8)
        let w = bounds.width
        if let balance {
            label("Кредиты",10,0,w/2,33,ink,12,true)
            label(balance,90,0,w-100,33,ink,12,true,.right)
        } else if let value = windowValue {
            let color: NSColor = value.remaining <= 20 ? .systemRed : accent
            label(name,10,5,w-54,18,ink,12,true)
            label("\(value.remaining)%",w-52,5,42,18,color,12,true,.right)
            rect(NSRect(x:10,y:25,width:w-20,height:3),track,1.5)
            if value.remaining > 0 {
                rect(NSRect(x:10,y:25,width:max(3,(w-20)*CGFloat(value.remaining)/100),height:3),color,1.5)
            }
            if let date = value.reset { label(Clock.date(Clock.local(date),"d MMM · HH:mm"),10,31,w-20,18,muted) }
        }
    }
}

final class ActivityView: Dashboard {
    var book = UsageBook()
    var page = ActivityPage(UsageBook(),1,Clock.local(Date()))
    var status = "Загрузка…"
    var hot = -1
    var mode = 1
    var focus = Clock.local(Date())
    var first: Date?, last: Date?
    var cumulative = false, selecting = false, saving = false
    var resize: (() -> Void)?
    var reduce: CGFloat = 0
    var step: CGFloat { [21,28-reduce,19,37,44][mode] }
    var top: CGFloat { mode == 1 ? 106 : 92 }
    var foot: CGFloat { top + CGFloat(page.rows)*step+4 }
    var height: CGFloat { foot+112 }
    var now: Date { Clock.local(Date()) }
    let labels = ["Часы","Дни","Недели","Месяцы","Годы"]
    private var tracking: NSTrackingArea?
    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect:.zero,options:[.activeAlways,.inVisibleRect,.mouseMoved,.mouseEnteredAndExited],owner:self,userInfo:nil)
        tracking = area; addTrackingArea(area)
    }
    func data(_ next: UsageBook?, _ message: String) {
        book = next ?? UsageBook(); status = message
        if next == nil { first = nil; last = nil; focus = now; selecting = false }
        rebuild(false)
    }
    func rebuild(_ layout: Bool = true) {
        page = ActivityPage(book,mode,focus)
        hot = -1
        needsDisplay = true
        if layout { resize?() }
    }
    func selectMode(_ m: Int) {
        focus = min(last ?? first ?? now,now)
        if m == 2 { focus = Clock.step(Clock.floor(focus,2),1,3) }
        mode = m; first = nil; last = nil; selecting = false; cumulative = false
        rebuild()
    }
    func navigate(_ n: Int) {
        if n == 0 {
            focus = now; first = nil; last = nil; selecting = false
            if mode == 2 { focus = Clock.step(Clock.floor(focus,2),1,3) }
        } else {
            if (n>0 && page.edges.last!>now) || (n<0 && Clock.calendar.component(.year,from:page.edges[0])<2001) { return }
            focus = Clock.step(focus,[1,3,4,4,4][mode],mode == 4 ? n*5 : n)
            if !selecting || last != nil { first = nil; last = nil }
        }
        rebuild()
    }
    func choose(_ index: Int) {
        guard page.cells.indices.contains(index), page.edges[index] <= now else { return }
        if selecting && first != nil && last == nil { last = page.edges[index] }
        else { first = page.edges[index]; last = nil }
        hot = -1; needsDisplay = true
    }
    func range(_ preview: Bool) -> (Date,Date) {
        let hover = preview && last == nil && page.cells.indices.contains(hot)
        var t = hover ? page.edges[hot] : last ?? first ?? Clock.floor(now,mode)
        if first == nil && !hover && (t >= page.edges.last! || t < page.edges[0]) { t = page.edges[page.cells.count-1] }
        if selecting, let first, last == nil || !hover { return (min(first,t),Clock.step(max(first,t),mode,1)) }
        return (cumulative ? page.edges[0] : t,Clock.step(t,mode,1))
    }
    func box(_ index: Int) -> NSRect {
        let n = index+page.offset
        let w = (bounds.width-16)/CGFloat(page.columns), side = min(w-3,step-3)
        return NSRect(x:8+CGFloat(n%page.columns)*w+(w-side)/2,
                      y:top+CGFloat(n/page.columns)*step+(step-side)/2,width:side,height:side)
    }
    func hit(_ p: NSPoint) -> Int {
        let w = bounds.width
        if p.y < 31 { return p.x>w-95 ? 201 : -1 }
        if p.y < 60 { return 210+max(0,min(4,Int((p.x-10)/((w-20)/5)))) }
        if p.y < 90 { return p.x < 40 ? 203 : p.x > w-40 ? 204 : 205 }
        if p.y >= foot+81 { return p.x < w-100 ? 202 : 206 }
        for i in page.cells.indices where box(i).contains(p) && page.edges[i]<=now { return i }
        return -1
    }
    var caption: String {
        let start = page.edges[0]
        switch mode {
        case 0: return "Итог с 00:00"
        case 1: return "Итог с "+Clock.date(start,"d MMMM")
        case 2: return "Итог с 1-й недели"
        case 3: return "Итог с января"
        default: return "Итог с "+Clock.date(start,"yyyy")+" г."
        }
    }
    override func mouseMoved(with event: NSEvent) {
        let n = hit(convert(event.locationInWindow,from:nil))
        if n == hot { return }
        hot = n; needsDisplay = true
        if n >= 0 { NSCursor.pointingHand.set() } else { NSCursor.arrow.set() }
        if page.cells.indices.contains(n) {
            let s = page.cells[n]
            var hint = selecting ? "Укажите границы интервала" : "Нажмите, чтобы закрепить значение"
            if let date = s.reset { hint += "\nСброс "+(s.confirmed ? "" : "≈ ")+Clock.date(date,"d MMM HH:mm") }
            if s.account != nil { hint += s.localOnly>0 ? "\nДни без данных профиля дополнены локально" : "\nТокены по данным профиля Codex" }
            if s.calls > 0 { hint += "\nНа этом устройстве: \(s.local) токенов" }
            toolTip = hint+"\nВремя и расход лимитов — по локальным замерам"
        } else {
            toolTip = [201:"Сохранить таблицу за выбранный период",202:caption+" по выбранную ячейку",203:"Раньше",
                       204:"Позже",205:"Вернуться к текущей дате",206:"Выберите первую и последнюю ячейку интервала"][n]
        }
    }
    override func mouseExited(with event: NSEvent) { hot = -1; NSCursor.arrow.set(); needsDisplay = true }
    override func mouseDown(with event: NSEvent) {
        let key = hit(convert(event.locationInWindow,from:nil))
        switch key {
        case 201: exportCSV()
        case 202: cumulative.toggle(); selecting = false; first = last ?? first; last = nil
        case 203: navigate(-1)
        case 204: navigate(1)
        case 205: navigate(0)
        case 206: selecting.toggle(); first = nil; last = nil; cumulative = false
        case 210...214: selectMode(key-210)
        default: choose(key)
        }
        needsDisplay = true
    }
    func exportCSV() {
        guard !saving, !book.empty, !selecting || last != nil else { return }
        let (a,b) = range(false)
        saving = true
        defer { saving = false }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.commaSeparatedText]
        panel.nameFieldStringValue = "CodexWeek-"+Clock.date(a,"yyyy-MM-dd")+"-"+labels[mode]+".csv"
        NSApp.activate(ignoringOtherApps:true)
        if panel.runModal() == .OK, let url = panel.url {
            do { try ActivityPage.csv(book,a,b,mode).write(to:url,atomically:true,encoding:.utf8) }
            catch { NSAlert(error:error).runModal() }
        }
    }
    func arrow(_ x: CGFloat, _ dir: CGFloat, _ enabled: Bool) {
        rect(NSRect(x:x,y:63,width:26,height:23),track,6)
        let p = NSBezierPath()
        p.move(to:NSPoint(x:x+13-dir*1.6,y:71))
        p.line(to:NSPoint(x:x+13+dir*1.6,y:74.5))
        p.line(to:NSPoint(x:x+13-dir*1.6,y:78))
        p.lineWidth = 1.5; p.lineCapStyle = .round; p.lineJoinStyle = .round
        (enabled ? ink : .tertiaryLabelColor).setStroke(); p.stroke()
    }
    func star(_ x: CGFloat,_ y: CGFloat) {
        let path = NSBezierPath()
        path.move(to:NSPoint(x:x,y:y-5))
        path.curve(to:NSPoint(x:x+5,y:y),controlPoint1:NSPoint(x:x+0.8,y:y-1.35),controlPoint2:NSPoint(x:x+1.35,y:y-0.8))
        path.curve(to:NSPoint(x:x,y:y+5),controlPoint1:NSPoint(x:x+1.35,y:y+0.8),controlPoint2:NSPoint(x:x+0.8,y:y+1.35))
        path.curve(to:NSPoint(x:x-5,y:y),controlPoint1:NSPoint(x:x-0.8,y:y+1.35),controlPoint2:NSPoint(x:x-1.35,y:y+0.8))
        path.curve(to:NSPoint(x:x,y:y-5),controlPoint1:NSPoint(x:x-1.35,y:y-0.8),controlPoint2:NSPoint(x:x-0.8,y:y-1.35))
        NSColor.black.withAlphaComponent(0.18).setStroke(); path.lineWidth = 1.2; path.stroke()
        NSColor.white.setFill();path.fill()
    }
    override func draw(_ dirtyRect: NSRect) {
        let w = bounds.width
        rect(bounds,card,8)
        label("Активность токенов",10,3,w-112,26,ink,12,true)
        label("Скачать CSV",w-98,3,88,26,book.empty || (selecting && last == nil) ? muted : accent,11,false,.center)
        rect(NSRect(x:8,y:31,width:w-16,height:27),track,6)
        let tab = (w-20)/5
        for i in 0..<5 {
            let x = 10+CGFloat(i)*tab
            if i==mode || hot==210+i { rect(NSRect(x:x,y:33,width:tab,height:23),i==mode ? .controlBackgroundColor : card,5) }
            label(labels[i],x,33,tab,22,i==mode ? ink : muted,11,i==mode,.center)
        }
        let title: String
        switch mode {
        case 0: title = Clock.date(focus,"d MMMM yyyy")
        case 1: title = Clock.date(focus,"LLLL yyyy").capitalized
        case 4: title = Clock.date(page.edges[0],"yyyy")+" – "+Clock.date(focus,"yyyy")
        default: title = Clock.date(focus,"yyyy")
        }
        arrow(8,-1,Clock.calendar.component(.year,from:page.edges[0])>2000)
        arrow(w-34,1,page.edges.last!<=now)
        label(title,36,62,w-72,24,ink,12,true,.center)
        if mode == 1 {
            let weekday = (w-16)/7
            for (i,s) in ["Пн","Вт","Ср","Чт","Пт","Сб","Вс"].enumerated() {
                label(s,8+CGFloat(i)*weekday,88,weekday,16,muted,10,false,.center)
            }
        }
        let (lo,hi) = range(false)
        var total = 0.0, peak = 1.0
        for cell in page.cells {
            let count = Double(cell.tokens ?? 0)
            total += count;peak = max(peak,cumulative ? total : count)
        }
        total = 0
        func blue(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat) -> NSColor {
            NSColor(srgbRed:r/255,green:g/255,blue:b/255,alpha:1)
        }
        let colors = [blue(25,74,114),blue(17,97,163),blue(13,122,210),blue(39,136,220)]
        let today = now
        for i in page.cells.indices {
            let frame = box(i), cell = page.cells[i], edge = page.edges[i]
            var amount = Double(cell.tokens ?? 0)
            total += amount
            if cumulative { amount = total }
            let future = edge>today
            let radius = min(5,frame.height/4)
            if !future { rect(frame,amount<=0 ? track : colors[min(3,Int(4*sqrt(amount/peak)))],radius) }
            if hot==i || (edge>=lo && edge<hi) { rect(frame,hot==i ? ink : accent,radius,outline:true) }
            var str = String(i+1)
            if mode==0 { str = String(format:"%02d",i) }
            if mode==3 { str = Clock.date(edge,"MMM").replacingOccurrences(of:".",with:"") }
            if mode==4 { str = Clock.date(edge,"yyyy") }
            let color: NSColor = future ? .tertiaryLabelColor : amount>0 ? .white : ink
            label(str,frame.minX,frame.minY,frame.width,frame.height,color,mode==2 || mode==0 || reduce>3 ? 10 : 11,false,.center)
            if cell.reset != nil && !future { star(frame.maxX-1,frame.minY+2) }
        }
        let (a,b) = range(true)
        let stats = book.sum(a,b,mode==0)
        let y = foot
        rect(NSRect(x:8,y:y,width:w-16,height:77),track,6)
        if selecting && first == nil && !page.cells.indices.contains(hot) {
            label("Выберите начало периода",17,y+6,w-33,21,ink,11.5,true)
            label("Затем нажмите последнюю ячейку.",17,y+28,w-33,18,muted)
            label("Можно листать календарь стрелками.",17,y+46,w-33,18,muted)
        } else { drawStats(stats,a,b,y,w) }
        rect(NSRect(x:10,y:y+88,width:21,height:12),cumulative ? accent : .systemGray,6)
        NSColor.white.setFill()
        NSBezierPath(ovalIn:NSRect(x:cumulative ? 21 : 12,y:y+90,width:8,height:8)).fill()
        label(caption,37,y+81,w-143,26,ink)
        rect(NSRect(x:w-96,y:y+82,width:87,height:24),selecting ? .controlBackgroundColor : track,5)
        let action = selecting ? (last != nil ? "Снять выбор" : "Отмена") : "Интервал"
        label(action,w-96,y+82,87,24,selecting ? accent : ink,11,false,.center)
    }
    private func drawStats(_ stats: Usage,_ a: Date,_ b: Date,_ y: CGFloat,_ w: CGFloat) {
        let multi = Clock.floor(a,1) != Clock.floor(b.addingTimeInterval(-1),1)
        let showReset = stats.reset != nil && !(mode == 0 && multi)
        var captionDate = ActivityPage.label(a,b,mode)
        if showReset && multi && (mode < 3 || (mode == 3 && b != Clock.step(a,3,1))) {
            captionDate = Clock.date(a,"dd.MM.yy")+" – "+Clock.date(b.addingTimeInterval(-1),"dd.MM.yy")
        }
        if showReset && mode == 1 && !multi { captionDate = Clock.date(a,"d MMMM yyyy") }
        label(captionDate,17,y+2,showReset ? w-125 : w-33,19,ink,11.5,true)
        if showReset, let date = stats.reset {
            star(w-99,y+12)
            label("Сброс "+(stats.confirmed ? "" : "≈ ")+Clock.date(date,multi ? "dd.MM" : "HH:mm"),w-91,y+2,79,20,muted,10)
        }
        let number = NumberFormatter()
        number.locale = Locale(identifier:"ru_RU"); number.numberStyle = .decimal
        let count = stats.tokens.flatMap { number.string(from:NSNumber(value:$0)) } ?? (status.hasSuffix("…") ? "Загрузка…" : "Нет данных")
        label("Токены",17,y+21,115,15,muted)
        label("В работе",w/2+6,y+21,109,15,muted)
        label(count,17,y+35,w/2-13,19,ink,12,true)
        label(stats.millis>0 ? stats.duration : (status.hasSuffix("…") ? "Загрузка…" : "Нет замеров"),w/2+6,y+35,w/2-20,19,ink,12,true)
        label(!stats.limits.isEmpty ? stats.limits : !status.isEmpty ? status : book.partial ? "Данные неполные" : "Нет замеров лимита",17,y+54,w-33,19,muted)
    }
}
