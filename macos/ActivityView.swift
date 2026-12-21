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
            start = Clock.step(Clock.floor(focus,3),3,-2)
            count = Int(Clock.step(start,3,3).timeIntervalSince(start)/86400)
        case 2:
            start = Clock.floor(jan4,2)
            count = Int(Clock.floor(Clock.step(jan4,4,1),2).timeIntervalSince(start)/604800)
        default: start = year; count = 12
        }
        offset = unit == 1 ? (cal.component(.weekday,from:start)+5)%7 : 0
        columns = unit == 1 ? (count+offset+6)/7 : [12,14,13,12][unit]
        rows = unit == 1 ? 7 : (count+columns-1)/columns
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
        let detail = Clock.step(start,unit,1) == end ? [0,0,1,1][unit] : unit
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

enum WidgetFont {
    static let heading = NSFont.systemFont(ofSize:13,weight:.semibold)
    static let body = NSFont.systemFont(ofSize:12)
    static let caption = NSFont.systemFont(ofSize:11)
}

class Dashboard: NSView {
    static let buttonHeight: CGFloat = 32
    override var isFlipped: Bool { true }
    var dark: Bool { effectiveAppearance.bestMatch(from:[.darkAqua,.aqua]) == .darkAqua }
    func rgb(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat) -> NSColor {
        NSColor(srgbRed:r/255,green:g/255,blue:b/255,alpha:1)
    }
    var card: NSColor { dark ? rgb(22,27,34) : .white }
    var track: NSColor { dark ? rgb(40,46,54) : rgb(234,238,242) }
    var edge: NSColor { dark ? rgb(61,68,77) : rgb(209,217,224) }
    var ink: NSColor { dark ? rgb(240,246,252) : rgb(31,35,40) }
    var muted: NSColor { dark ? rgb(145,152,161) : rgb(89,99,110) }
    var accent: NSColor { dark ? rgb(68,147,248) : rgb(9,105,218) }
    func surface(){
        rect(bounds,card,8)
    }
    func rect(_ frame: NSRect, _ color: NSColor, _ radius: CGFloat) {
        let p = NSBezierPath(roundedRect:frame,xRadius:radius,yRadius:radius)
        color.setFill(); p.fill()
    }
    func label(_ text: String, _ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat,
               _ color: NSColor, _ size: CGFloat = 11, _ strong: Bool = false, _ align: NSTextAlignment = .left) {
        let font = strong ? WidgetFont.heading : (size < 12 ? WidgetFont.caption : WidgetFont.body)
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
        surface()
        let w = bounds.width
        if let balance {
            label("Кредиты",12,0,w/2,36,ink,12,true)
            label(balance,92,0,w-104,36,ink,12,true,.right)
        } else if let value = windowValue {
            let color: NSColor = value.remaining <= 20 ? (dark ? rgb(248,81,73) : .systemRed) : (name == "Неделя" ? ink : accent)
            label(name,12,8,w-56,16,ink,12,true)
            label("\(value.remaining)%",w-56,8,44,16,color,12,true,.right)
            rect(NSRect(x:12,y:32,width:w-24,height:4),track,2)
            if value.remaining > 0 {
                rect(NSRect(x:12,y:32,width:max(4,(w-24)*CGFloat(value.remaining)/100),height:4),color,2)
            }
            if let date = value.reset { label(Clock.date(Clock.local(date),"d MMM · HH:mm"),12,44,w-24,16,muted) }
        }
    }
}

final class ActivityView: Dashboard {
    var book = UsageBook()
    var page = ActivityPage(UsageBook(),1,Clock.local(Date()))
    var status = "Загрузка…"
    private var hintTimer: Timer?
    private(set) var showingHint = false
    var hot = -1 {
        didSet {
            hintTimer?.invalidate()
            let quick = showingHint
            showingHint = false
            guard hot>=0, hot<210 else { return }
            hintTimer = Timer.scheduledTimer(withTimeInterval:quick ? 0.1 : 0.38,repeats:false){ [weak self] _ in
                guard let self, self.window?.isVisible == true, self.hot>=0 else { return }
                self.showingHint = true
                self.needsDisplay = true
                self.hintTimer = Timer.scheduledTimer(withTimeInterval:10,repeats:false){ [weak self] _ in
                    self?.showingHint = false
                    self?.needsDisplay = true
                }
            }
        }
    }
    override func viewWillMove(toWindow newWindow: NSWindow?) {
        if newWindow == nil { hot = -1 }
        super.viewWillMove(toWindow:newWindow)
    }
    var mode = 1
    var focus = Clock.local(Date())
    var first: Date?, last: Date?
    var cumulative = false, selecting = false, saving = false
    var resize: (() -> Void)?
    var menuOpen = false
    static let cardWidth: CGFloat = 312
    var hasFiveHour = false
    let inset: CGFloat = 12, button: CGFloat = Dashboard.buttonHeight, nav: CGFloat = 96, gutter: CGFloat = 4
    var inner: CGFloat { Self.cardWidth - 2*inset }
    let pitch: CGFloat = 16
    var leftEdge: CGFloat {
        let legend: CGFloat = mode == 3 ? 0 : (mode == 1 ? 32 : 48)
        return (Self.cardWidth - pitch*CGFloat(page.columns) + gutter + legend)/2
    }
    var top: CGFloat { nav + button + (mode == 1 || mode == 3 ? 32 : 16) }
    var foot: CGFloat { top + CGFloat(page.rows)*pitch - gutter + 36 }
    var summaryHeight: CGFloat { 3*button+16 }
    var optionHeight: CGFloat { button }
    var height: CGFloat { foot+52+summaryHeight }
    func showFive(_ stats: Usage) -> Bool { hasFiveHour && stats.five != nil }
    var now: Date { Clock.local(Date()) }
    var canExport: Bool { !book.empty && (!selecting || last != nil) }
    let labels = ["Часы","Дни","Недели","Месяцы"]
    lazy var tabs: [NSRect] = {
        let attributes: [NSAttributedString.Key:Any] = [.font:WidgetFont.body]
        let widths = self.labels.map { ($0 as NSString).size(withAttributes:attributes).width }
        let spare = (self.inner-8-widths.reduce(0,+))/CGFloat(widths.count)
        var x = self.inset+4
        return widths.map { width in
            let frame = NSRect(x:x,y:52,width:width+spare,height:self.button)
            x = frame.maxX
            return frame
        }
    }()
    private var tracking: NSTrackingArea?
    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect:.zero,options:[.activeAlways,.inVisibleRect,.mouseMoved,.mouseEnteredAndExited],owner:self,userInfo:nil)
        tracking = area; addTrackingArea(area)
    }
    func data(_ next: UsageBook?, _ message: String) {
        book = next ?? UsageBook(); status = message
        if next == nil { first = nil; last = nil; focus = now; selecting = false; cumulative = false; menuOpen = false }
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
        menuOpen = false; mode = m; first = nil; last = nil; selecting = false; cumulative = false
        rebuild()
    }
    func navigate(_ n: Int) {
        menuOpen = false
        if n == 0 {
            focus = now; first = nil; last = nil; selecting = false; cumulative = false
            if mode == 2 { focus = Clock.step(Clock.floor(focus,2),1,3) }
        } else {
            if (n>0 && page.edges.last!>now) || (n<0 && Clock.calendar.component(.year,from:page.edges[0])<2001) { return }
            focus = Clock.step(focus,[1,3,4,4][mode],mode == 1 ? 3*n : n)
            if !selecting || last != nil { first = nil; last = nil; selecting = false }
        }
        rebuild()
    }
    func choose(_ index: Int) {
        guard page.cells.indices.contains(index), page.edges[index] <= now else { return }
        if selecting && first != nil && last == nil { last = page.edges[index] }
        else { if last != nil { selecting = false }; first = page.edges[index]; last = nil }
        menuOpen = false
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
        let side = pitch-gutter
        let col = mode == 1 ? n/7 : n%page.columns
        let row = mode == 1 ? n%7 : n/page.columns
        return NSRect(x:leftEdge+CGFloat(col)*pitch,y:top+CGFloat(row)*pitch,width:side,height:side)
    }
    func hit(_ p: NSPoint) -> Int {
        let x = p.x-inset
        guard x>=0 && x<inner else { return -1 }
        if p.y>=8 && p.y<8+button && x>=inner-button { return canExport ? 201 : -1 }
        if p.y>=48 && p.y<88 { return tabs.firstIndex(where:{ $0.contains(p) }).map { 210+$0 } ?? -1 }
        if p.y>=nav && p.y<nav+button {
            if x<button { return Clock.calendar.component(.year,from:page.edges[0])>2000 ? 203 : -1 }
            if x>=inner-button { return page.edges.last!<=now ? 204 : -1 }
            return x>=40 && x<inner-40 ? 205 : -1
        }
        if p.y>=foot && p.y<foot+button { return 207 }
        let optionY = p.y-foot-button-8
        if menuOpen && optionY>=0 && optionY<summaryHeight {
            let row = Int(optionY/(optionHeight+8))
            if optionY-CGFloat(row)*(optionHeight+8)<optionHeight { return [208,202,206][row] }
        }
        for i in page.cells.indices where box(i).contains(p) && page.edges[i]<=now { return i }
        return -1
    }
    override func mouseMoved(with event: NSEvent) {
        let n = hit(convert(event.locationInWindow,from:nil))
        if n == hot { return }
        hot = n; needsDisplay = true
        if n >= 0 { NSCursor.pointingHand.set() } else { NSCursor.arrow.set() }
    }
    private func hintLines(_ n: Int) -> [String] {
        if page.cells.indices.contains(n) {
            let s = page.cells[n]
            var lines = [ActivityPage.label(page.edges[n],page.edges[n+1],mode)]
            if let date = s.reset { lines.append("Сброс "+(s.confirmed ? "" : "≈ ")+Clock.date(date,"d MMM · HH:mm")) }
            if s.account != nil { lines.append(s.localOnly>0 ? "Токены из профиля и с устройства" : "Токены из профиля Codex") }
            if s.calls > 0 {
                let formatter = NumberFormatter()
                formatter.locale = Locale(identifier:"ru_RU")
                formatter.numberStyle = .decimal
                let tokens = formatter.string(from:NSNumber(value:s.local)) ?? String(s.local)
                lines.append("Локально: "+tokens+" токенов")
            }
            if s.millis>0 || s.week != nil || s.five != nil { lines.append("Время и лимиты по локальным замерам") }
            lines.append(selecting && last == nil ? (first == nil ? "Выберите начало периода" : "Выберите конец периода") : "Нажмите, чтобы закрепить выбор")
            return lines
        }
        switch n {
        case 201: return ["Скачать CSV за выбранный период"]
        case 202: return ["Сумма с начала календаря","До выбранной ячейки включительно"]
        case 203: return ["Раньше"]
        case 204: return ["Позже"]
        case 205: return ["Вернуться к текущей дате"]
        case 206: return ["Выберите начало и конец периода"]
        case 207: return ["Выбрать период для сводки и CSV"]
        default: return []
        }
    }
    private func drawHint() {
        guard showingHint else { return }
        let lines = hintLines(hot)
        guard !lines.isEmpty else { return }
        let cell = page.cells.indices.contains(hot)
        let h = CGFloat(20+16*lines.count)
        var y: CGFloat = hot==201 ? 48 : (hot>=206 || hot==202) ? foot-h-8 : nav+button+8
        var width: CGFloat = 0
        for (i,line) in lines.enumerated() {
            let font = i==0 && lines.count>1 ? WidgetFont.heading : WidgetFont.body
            width = max(width,(line as NSString).size(withAttributes:[.font:font]).width)
        }
        let w = cell ? inner : min(inner,ceil(width/4)*4+24)
        let x = cell || hot==203 ? inset : (hot==201 || hot==204) ? bounds.width-inset-w : (bounds.width-w)/2
        let panelTop: CGFloat = cell ? (h<=80 ? 48 : 8) : y
        if cell {
            y = panelTop+(nav+button-panelTop-h)/2
            rect(NSRect(x:4,y:panelTop-4,width:bounds.width-8,height:nav+button-panelTop+8),card,4)
        } else {
            rect(NSRect(x:x,y:y+3,width:w,height:h),NSColor.black.withAlphaComponent(0.25),8)
        }
        rect(NSRect(x:x,y:panelTop,width:w,height:cell ? nav+button-panelTop : h),dark ? edge : rgb(22,27,34),8)
        for (i,line) in lines.enumerated(){
            let color = i==0 ? rgb(240,246,252) : (cell && i==lines.count-1) ? rgb(121,192,255) : rgb(201,209,217)
            let dy = CGFloat(8+i*16+(i==0 ? 0 : 4))
            label(line,x+12,y+dy,w-24,lines.count==1 ? 20 : 16,color,12,i==0 && lines.count>1)
        }
    }
    override func mouseExited(with event: NSEvent) { hot = -1; NSCursor.arrow.set(); needsDisplay = true }
    override func mouseDown(with event: NSEvent) {
        let key = hit(convert(event.locationInWindow,from:nil))
        activateItem(key)
    }
    func activateItem(_ key: Int) {
        hot = -1
        switch key {
        case 201: exportCSV()
        case 207: menuOpen.toggle();hot = -1
        case 202,206,208:
            menuOpen = false;hot = -1
            first = key == 206 ? nil : (last ?? first)
            last = nil;selecting = key == 206;cumulative = key == 202
        case 203: navigate(-1)
        case 204: navigate(1)
        case 205: navigate(0)
        case 210...213: selectMode(key-210)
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
    func stroke(_ color: NSColor,_ points: NSPoint...) {
        let p = NSBezierPath()
        p.move(to:points[0])
        for point in points.dropFirst() { p.line(to:point) }
        p.lineWidth = 1.6; p.lineCapStyle = .round; p.lineJoinStyle = .round
        color.setStroke(); p.stroke()
    }
    func arrow(_ x: CGFloat, _ dir: CGFloat, _ enabled: Bool) {
        let key = dir<0 ? 203 : 204
        rect(NSRect(x:x,y:nav,width:button,height:button),enabled && hot == key ? edge : track,7)
        let cx = x+16, cy = nav+16
        stroke(enabled ? ink : .tertiaryLabelColor,NSPoint(x:cx-2*dir,y:cy-4),NSPoint(x:cx+2*dir,y:cy),NSPoint(x:cx-2*dir,y:cy+4))
    }
    func download(_ x: CGFloat) {
        rect(NSRect(x:x,y:8,width:button,height:button),hot == 201 ? edge : track,8)
        let fg = canExport ? ink : NSColor.tertiaryLabelColor
        stroke(fg,NSPoint(x:x+16,y:18),NSPoint(x:x+16,y:26))
        stroke(fg,NSPoint(x:x+12,y:22),NSPoint(x:x+16,y:26),NSPoint(x:x+20,y:22))
        stroke(fg,NSPoint(x:x+10,y:30),NSPoint(x:x+22,y:30))
    }
    func star(_ x: CGFloat,_ y: CGFloat) {
        let path = NSBezierPath()
        path.move(to:NSPoint(x:x,y:y-4))
        path.curve(to:NSPoint(x:x+4,y:y),controlPoint1:NSPoint(x:x+0.64,y:y-1.08),controlPoint2:NSPoint(x:x+1.08,y:y-0.64))
        path.curve(to:NSPoint(x:x,y:y+4),controlPoint1:NSPoint(x:x+1.08,y:y+0.64),controlPoint2:NSPoint(x:x+0.64,y:y+1.08))
        path.curve(to:NSPoint(x:x-4,y:y),controlPoint1:NSPoint(x:x-0.64,y:y+1.08),controlPoint2:NSPoint(x:x-1.08,y:y+0.64))
        path.curve(to:NSPoint(x:x,y:y-4),controlPoint1:NSPoint(x:x-1.08,y:y-0.64),controlPoint2:NSPoint(x:x-0.64,y:y-1.08))
        NSColor.white.setFill();path.fill()
    }
    override func draw(_ dirtyRect: NSRect) {
        let w = bounds.width
        surface()
        label("Активность токенов",12,8,inner-40,button,ink,13,true)
        download(w-44)
        rect(NSRect(x:inset,y:48,width:inner,height:button+8),track,8)
        for i in labels.indices {
            let frame = tabs[i]
            if i==mode || hot==210+i {
                rect(frame,i==mode ? rgb(31,111,235) : edge,6)
            }
            label(labels[i],frame.minX,frame.minY,frame.width,frame.height,i==mode ? .white : ink,12,false,.center)
        }
        let title: String
        switch mode {
        case 0: title = Clock.date(focus,"d MMMM yyyy")
        case 1:
            let same = Clock.floor(page.edges[0],4) == Clock.floor(focus,4)
            let start = Clock.date(page.edges[0],same ? "MMM" : "MMM yy")
            title = (start+" – "+Clock.date(focus,"MMM yyyy")).capitalized
        default: title = Clock.date(focus,"yyyy")
        }
        arrow(12,-1,Clock.calendar.component(.year,from:page.edges[0])>2000)
        arrow(w-44,1,page.edges.last!<=now)
        rect(NSRect(x:52,y:nav,width:w-104,height:button),hot == 205 ? edge : track,7)
        label(title,52,nav,w-104,button,ink,12,true,.center)
        drawAxes()
        drawGrid()
        drawStats(w)
        drawHint()
    }
    private func drawAxes() {
        if mode == 1 {
            for (i,s) in ["Пн","Ср","Пт","Вс"].enumerated() {
                label(s,leftEdge-32,top-4+CGFloat(i)*32,24,20,muted,12,false,.center)
            }
        }
        if mode == 1 || mode == 3 {
            for i in page.cells.indices {
                let show = mode == 1 ? Clock.calendar.component(.day,from:page.edges[i])==1 : i%3==0
                if !show { continue }
                let s = Clock.date(page.edges[i],"MMM").replacingOccurrences(of:".",with:"")
                label(s,box(i).minX,top-24,44,20,muted,12)
            }
        } else {
            for i in 0..<page.rows {
                let start = i*page.columns+(mode==2 ? 1 : 0)
                let end = min(start+page.columns-1,page.cells.count+(mode==2 ? 0 : -1))
                let s = String(format:"%02d",start) + (start==end ? "" : String(format:"–%02d",end))
                label(s,leftEdge-48,top-4+CGFloat(i)*pitch,40,20,muted,11,false,.right)
            }
        }
    }
    var activityColors: [NSColor] {
        if dark { return [track,rgb(3,58,22),rgb(25,108,46),rgb(46,160,67),rgb(86,211,100)] }
        return [rgb(239,242,245),rgb(183,231,196),rgb(117,210,143),rgb(53,180,89),rgb(22,132,60)]
    }
    private func drawGrid() {
        let (lo,hi) = range(false)
        var peak = 1.0
        for cell in page.cells { peak = max(peak,Double(cell.tokens ?? 0)) }
        let colors = activityColors
        let legend = foot-24, x = bounds.midX-38
        label("Меньше",x-74,legend-4,64,20,muted,12,false,.right)
        for i in colors.indices {
            rect(NSRect(x:x+CGFloat(i)*16,y:legend,width:12,height:12),colors[i],3)
        }
        label("Больше",x+86,legend-4,64,20,muted,12)
        let today = now
        for i in page.cells.indices {
            let frame = box(i), cell = page.cells[i], edge = page.edges[i]
            let amount = Double(cell.tokens ?? 0)
            let future = edge>today
            let index = future || amount<=0 ? 0 : min(4,1+Int(4*amount/peak))
            var fill = colors[index]
            if hot==i { fill = rgb(68,147,248) }
            else if edge==lo || page.edges[i+1]==hi { fill = rgb(31,111,235) }
            else if (cumulative || last != nil) && (edge<lo || edge>=hi) { fill = fill.withAlphaComponent(0.39) }
            rect(frame,fill,2)
            if cell.reset != nil && !future { star(frame.midX,frame.midY) }
        }
    }
    private func drawStats(_ w: CGFloat) {
        let (a,b) = range(!menuOpen)
        let stats = book.sum(a,b,mode==0)
        let pending = selecting && last == nil
        var title = ActivityPage.label(a,b,mode)
        if pending { title = first == nil ? "Выберите начало периода" : "Выберите конец периода" }
        rect(NSRect(x:inset,y:foot,width:inner,height:button),hot == 207 || menuOpen ? edge : track,7)
        if !pending && stats.reset != nil { star(24,foot+16) }
        label(title,32,foot,w-64,button,ink,12,true,.center)
        let dy: CGFloat = menuOpen ? -2 : 2
        let cx = w-28, cy = foot+16
        stroke(muted,NSPoint(x:cx-4,y:cy-dy),NSPoint(x:cx,y:cy+dy),NSPoint(x:cx+4,y:cy-dy))
        let y = foot+button+8
        if menuOpen {
            let end = last ?? first ?? Clock.step(b,mode,-1)
            let span = ActivityPage.label(page.edges[0],Clock.step(end,mode,1),mode)
            let single = ["Один час","Один день","Одна неделя","Один месяц"][mode]
            let items = [single,"Итого за "+span,"Указать свой период"]
            let keys = [208,202,206]
            let active = selecting ? 2 : cumulative ? 1 : 0
            for i in items.indices {
                let top = y+CGFloat(i)*(optionHeight+8)
                rect(NSRect(x:inset,y:top,width:inner,height:optionHeight),hot==keys[i] ? edge : track,7)
                label(items[i],inset,top,inner,optionHeight,i==active ? accent : ink,12,false,.center)
            }
            return
        }
        rect(NSRect(x:inset,y:y,width:inner,height:summaryHeight),dark ? rgb(33,38,45) : track,7)
        if pending && first == nil {
            let t = y+(summaryHeight-72)/2
            label("Нажмите две ячейки",inset,t,inner,24,ink,12,true,.center)
            label("Выберите первую и последнюю ячейку.",inset,t+24,inner,24,muted,12,false,.center)
            label("Страницы можно листать.",inset,t+48,inner,24,muted,12,false,.center)
            return
        }
        let number = NumberFormatter()
        number.locale = Locale(identifier:"ru_RU"); number.numberStyle = .decimal
        let missing = status.hasSuffix("…") ? "Загрузка…" : "Нет данных"
        let count = stats.tokens.flatMap { number.string(from:NSNumber(value:$0)) } ?? missing
        func row(_ dy: CGFloat, _ key: String, _ value: String) {
            label(key,24,y+dy,125,24,muted,12)
            label(value,140,y+dy,w-164,24,ink,13,true,.right)
        }
        func percent(_ value: Double?) -> String { value.map { "≈ "+Usage.decimal($0)+" %" } ?? "Нет замеров" }
        let five = showFive(stats)
        let step: CGFloat = five ? 24 : (summaryHeight-40)/2
        row(8,"Токены",count)
        row(8+step,"В работе",stats.millis>0 ? stats.duration : missing)
        if five { row(56,"Из лимита на 5 ч",percent(stats.five)) }
        if !status.isEmpty && !five && stats.week == nil {
            label(status,inset,y+summaryHeight-32,inner,24,muted,12,false,.center)
        } else {
            row(summaryHeight-32,"Из лимита недели",percent(stats.week))
        }
    }
}
