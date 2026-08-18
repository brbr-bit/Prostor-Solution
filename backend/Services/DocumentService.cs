using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;
using Prostor.Api.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Prostor.Api.Services;

public sealed class DocumentService(IConfiguration configuration, TemplateService templates, CostEstimationService costs)
{
    private readonly string _dir = configuration["GENERATED_DIR"] ?? Environment.GetEnvironmentVariable("GENERATED_DIR") ?? "/app/generated";
    private readonly string _dataDir = configuration["DATA_DIR"] ?? Environment.GetEnvironmentVariable("DATA_DIR") ?? "/app/data";

    public async Task<(string Path,string MediaType,string Name)> CreateDocxAsync(ExportRequest req,CancellationToken ct=default)
    {
        var template=await templates.GetAsync(req.TemplateId,ct)??throw new KeyNotFoundException("Шаблон ТЗ не найден.");
        var path=Path.Combine(EnsureDir(),$"Техническое_задание_{Safe(req.Title)}_{Token()}.docx");
        WriteDocx(path,template,req.Title,req.Payload,req.Readiness,Risks(req.Risks),null);
        return(path,"application/vnd.openxmlformats-officedocument.wordprocessingml.document",Path.GetFileName(path));
    }

    public async Task<(string Path,string MediaType,string Name)> CreatePdfAsync(ExportRequest req,CancellationToken ct=default)
    {
        var template=await templates.GetAsync(req.TemplateId,ct)??throw new KeyNotFoundException("Шаблон ТЗ не найден.");
        var path=Path.Combine(EnsureDir(),$"Краткая_версия_{Safe(req.Title)}_{Token()}.pdf");
        WritePdf(path,template,req.Title,req.Payload,req.Readiness,Risks(req.Risks));
        return(path,"application/pdf",Path.GetFileName(path));
    }

    public async Task<(string Path,string MediaType,string Name)> CreatePackageAsync(JsonObject draft,JsonObject template,CancellationToken ct=default)
    {
        var id=Token();
        var title=Text(draft["title"]);
        var payload=draft["payload"]?.DeepClone().AsObject()??new JsonObject();
        var contractorName=Text(draft["contractor_name"]);
        if(!string.IsNullOrWhiteSpace(contractorName))
        {
            payload["contractor_name"]=contractorName;
            if(string.IsNullOrWhiteSpace(Text(payload["contractor_short_name"])))payload["contractor_short_name"]=contractorName;
        }
        var readiness=Int(draft["readiness"]);
        var risks=draft["risks"] is JsonArray a?Risks(a):[];
        var estimate=await costs.EstimateAsync(Text(draft["template_id"]),payload,Text(draft["id"]),ct);
        var workDir=Path.Combine(EnsureDir(),$"package_{id}");
        Directory.CreateDirectory(workDir);

        var docx=Path.Combine(workDir,"01_Техническое_задание.docx");
        WriteDocx(docx,template,title,payload,readiness,risks,estimate);
        var calendar=Path.Combine(workDir,"02_Календарный_план.xlsx");
        WriteCalendar(calendar,title,payload,estimate);
        var calc=Path.Combine(workDir,"03_Ориентировочная_стоимость.xlsx");
        WriteEstimate(calc,title,estimate);

        var zip=Path.Combine(EnsureDir(),$"Пакет_документов_{Safe(title)}_{id}.zip");
        if(File.Exists(zip))File.Delete(zip);
        using(var archive=ZipFile.Open(zip,ZipArchiveMode.Create))
        {
            foreach(var f in new[]{docx,calendar,calc})
                archive.CreateEntryFromFile(f,Path.GetFileName(f),CompressionLevel.Optimal);
        }
        return(zip,"application/zip",Path.GetFileName(zip));
    }

    private void WriteDocx(string path,JsonObject template,string title,JsonObject payload,int readiness,List<Risk> risks,CostEstimate? estimate)
    {
        var sourcePath=SourcePath(template);
        if(sourcePath is not null&&File.Exists(sourcePath))
        {
            File.Copy(sourcePath,path,true);
            FillSourceTemplate(path,template,title,payload,readiness,risks,estimate);
            return;
        }
        WriteFallbackDocx(path,template,title,payload,readiness,risks,estimate);
    }

    private void FillSourceTemplate(string path,JsonObject template,string title,JsonObject payload,int readiness,List<Risk> risks,CostEstimate? estimate)
    {
        using var doc=WordprocessingDocument.Open(path,true);
        var main=doc.MainDocumentPart??throw new InvalidDataException("В исходном DOCX отсутствует основная часть документа.");
        var replacements=BuildReplacements(payload);
        if(main.Document is not null)ReplaceInRoot(main.Document,replacements,payload);
        foreach(var h in main.HeaderParts)if(h.Header is not null)ReplaceInRoot(h.Header,replacements,payload);
        foreach(var f in main.FooterParts)if(f.Footer is not null)ReplaceInRoot(f.Footer,replacements,payload);
        main.Document?.Save();
    }

    private static Dictionary<string,string> BuildReplacements(JsonObject payload)
    {
        var objectName=First(payload,"object_name","field_name");
        var customerFull=First(payload,"customer_full_name");
        var customerShort=First(payload,"customer_short_name");
        var contractorName=First(payload,"contractor_name","contractor_short_name");
        var contractorShort=First(payload,"contractor_short_name","contractor_name");
        var customerPosition=First(payload,"customer_signatory_position");
        var customerSignatory=First(payload,"customer_signatory_name");
        var contractorPosition=First(payload,"contractor_signatory_position");
        var contractorSignatory=First(payload,"contractor_signatory_name");
        var contractNumber=First(payload,"contract_number");
        var contractDate=DateText(payload["contract_date"]);
        var orderNumber=First(payload,"order_number");
        var orderDate=DateText(payload["order_date"]);
        var location=First(payload,"document_work_location","work_location");
        var endDate=DateText(payload["end_date"]);
        return new Dictionary<string,string>(StringComparer.Ordinal)
        {
            ["{Полное-Наименование-ДО-Заказчика}"]=customerFull,
            ["{Полное-Наименование-Заказчика}"]=customerFull,
            ["{Краткое-Наименование-ДО-Заказчика}"]=customerShort,
            ["{Краткое-Наименование-Заказчика}"]=customerShort,
            ["{Краткое-Наименование-ДО-Исполнителя}"]=contractorShort,
            ["{Краткое-Наименование-Исполнителя}"]=contractorShort,
            ["{Полное-Наименование-Исполнителя}"]=contractorName,
            ["{Должность-Подписанта-Заказчика}"]=customerPosition,
            ["{ФИО-Подписанта-Заказчика}"]=customerSignatory,
            ["{Должность-Подписанта-Исполнителя}"]=contractorPosition,
            ["{ФИО-Подписанта-Исполнителя}"]=contractorSignatory,
            ["{Номер-Договора}"]=contractNumber,
            ["{Дата-Договора}"]=contractDate,
            ["{Номер-Заказа}"]=orderNumber,
            ["{Дата-Заказа}"]=orderDate,
            ["{Город-Заказа}"]=location,
            ["{Город-Выполнения-Работ}"]=location,
            ["{Город-Выполнения-Камеральных-Работ}"]=location,
            ["{Дата-Завершения-Договора}"]=endDate,
            ["{Дата-Окончания-Работ}"]=endDate,
            ["{Наименование-Месторождения}"]=objectName,
            ["{Название-Месторождения}"]=objectName,
            ["<<Название>>"]=objectName
        }.Where(x=>!string.IsNullOrWhiteSpace(x.Value)).ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
    }

    private static void ReplaceInRoot(OpenXmlElement root,IReadOnlyDictionary<string,string> replacements,JsonObject payload)
    {
        foreach(var p in root.Descendants<W.Paragraph>().ToList())ReplaceInParagraph(p,replacements,payload);
    }

    private static void ReplaceInParagraph(W.Paragraph p,IReadOnlyDictionary<string,string> replacements,JsonObject payload)
    {
        var texts=p.Descendants<W.Text>().ToList();
        if(texts.Count==0)return;
        foreach(var t in texts)
        {
            var value=t.Text;
            foreach(var x in replacements)value=value.Replace(x.Key,x.Value,StringComparison.Ordinal);
            t.Text=value;
        }
        var combined=string.Concat(texts.Select(x=>x.Text));
        var updated=combined;
        foreach(var x in replacements)updated=updated.Replace(x.Key,x.Value,StringComparison.Ordinal);
        var objectName=First(payload,"object_name","field_name");
        if(!string.IsNullOrWhiteSpace(objectName))
        {
            updated=Regex.Replace(updated,@"_{4,}(?=\s+(?:нефтяного\s+)?месторожд(?:ения|ению))",_=>objectName);
            updated=updated.Replace("<<Название>>",objectName,StringComparison.Ordinal);
        }
        var orderNumber=First(payload,"order_number");var contractNumber=First(payload,"contract_number");var orderDate=DateText(payload["order_date"]);var contractDate=DateText(payload["contract_date"]);
        var start=DateText(payload["start_date"]);var end=DateText(payload["end_date"]);
        var trimmed=updated.TrimStart();
        if(!string.IsNullOrWhiteSpace(orderNumber)&&trimmed.StartsWith("к Заказу",StringComparison.OrdinalIgnoreCase))
            updated=Regex.Replace(updated,@"(?i)(к\s+Заказу\s*№\s*)[_/\s]+",m=>m.Groups[1].Value+orderNumber+" ");
        if(!string.IsNullOrWhiteSpace(contractNumber)&&trimmed.Contains("Договор",StringComparison.OrdinalIgnoreCase))
            updated=Regex.Replace(updated,@"(?i)(Договору\s*№\s*)[_/\s]+",m=>m.Groups[1].Value+contractNumber+" ");
        if(!string.IsNullOrWhiteSpace(orderDate)&&trimmed.StartsWith("к Заказу",StringComparison.OrdinalIgnoreCase))
            updated=Regex.Replace(updated,@"(?i)от\s+[«""]?[_\.\s]+(?:20__|202_|20_)?\s*г?\.?",m=>"от "+orderDate+" г.");
        if(!string.IsNullOrWhiteSpace(contractDate)&&trimmed.Contains("Договор",StringComparison.OrdinalIgnoreCase))
            updated=Regex.Replace(updated,@"(?i)от\s+[«""]?[_\.\s]+(?:20__|202_|20_)?\s*г?\.?",m=>"от "+contractDate+" г.");
        if(!string.IsNullOrWhiteSpace(start)&&Regex.IsMatch(trimmed,@"^Начало(?:\s+работ)?\s*[:–-]",RegexOptions.IgnoreCase))
            updated=Regex.Replace(updated,@"(?i)(Начало(?:\s+работ)?\s*[:–-]).*$",$"$1 {start} г.");
        if(!string.IsNullOrWhiteSpace(end)&&Regex.IsMatch(trimmed,@"^Окончание(?:\s+работ)?\s*[:–-]",RegexOptions.IgnoreCase))
            updated=Regex.Replace(updated,@"(?i)(Окончание(?:\s+работ)?\s*[:–-]).*$",$"$1 {end} г.");
        if(updated==combined)return;
        texts[0].Text=updated;texts[0].Space=SpaceProcessingModeValues.Preserve;
        for(var i=1;i<texts.Count;i++)texts[i].Text=string.Empty;
    }

    private static W.Paragraph Paragraph(string text,bool bold=false,int size=22,bool pageBreakBefore=false)
    {
        var pp=new W.ParagraphProperties();
        if(pageBreakBefore)pp.Append(new W.PageBreakBefore());
        var rp=new W.RunProperties(new W.RunFonts{Ascii="Times New Roman",HighAnsi="Times New Roman",EastAsia="Times New Roman"},new W.FontSize{Val=size.ToString(CultureInfo.InvariantCulture)});
        if(bold)rp.Append(new W.Bold());
        return new W.Paragraph(pp,new W.Run(rp,new W.Text(text??""){Space=SpaceProcessingModeValues.Preserve}));
    }
    private static W.Paragraph LabelParagraph(string label,string value)
    {
        var p=new W.Paragraph();
        var font=new W.RunFonts{Ascii="Times New Roman",HighAnsi="Times New Roman",EastAsia="Times New Roman"};
        p.Append(new W.Run(new W.RunProperties((W.RunFonts)font.CloneNode(true),new W.FontSize{Val="20"},new W.Bold()),new W.Text(label+": ")));
        p.Append(new W.Run(new W.RunProperties((W.RunFonts)font.CloneNode(true),new W.FontSize{Val="20"}),new W.Text(value){Space=SpaceProcessingModeValues.Preserve}));
        return p;
    }

    private static void WriteFallbackDocx(string path,JsonObject template,string title,JsonObject payload,int readiness,List<Risk> risks,CostEstimate? estimate)
    {
        using var doc=WordprocessingDocument.Create(path,WordprocessingDocumentType.Document);var main=doc.AddMainDocumentPart();main.Document=new W.Document();var body=main.Document.AppendChild(new W.Body());
        body.Append(Paragraph("ТЕХНИЧЕСКОЕ ЗАДАНИЕ",true,32));body.Append(Paragraph(title,true,26));body.Append(Paragraph($"Тип: {Text(template["name"])}"));
        if(estimate is not null)body.Append(Paragraph($"Ориентировочная стоимость: {Money(estimate.ExpectedAmount)} ₽ (диапазон {Money(estimate.MinAmount)}–{Money(estimate.MaxAmount)} ₽)",true));
        foreach(var section in template["sections"]?.AsArray().OfType<JsonObject>()??[]){body.Append(Paragraph(Text(section["title"]),true,24));foreach(var field in section["fields"]?.AsArray().OfType<JsonObject>()??[]){var key=Text(field["key"]);if(Filled(payload[key]))body.Append(LabelParagraph(Text(field["label"]),Format(payload[key])));}}
        body.Append(Paragraph($"Готовность: {readiness}%",true));foreach(var risk in risks)body.Append(Paragraph($"{Severity(risk.Severity)}: {risk.Message}"));main.Document.Save();
    }

    private void WritePdf(string path,JsonObject template,string title,JsonObject payload,int readiness,List<Risk> risks)
    {
        QuestPDF.Settings.License=LicenseType.Community;
        Document.Create(c=>c.Page(p=>{p.Size(PageSizes.A4);p.Margin(35);p.DefaultTextStyle(x=>x.FontFamily("DejaVu Sans").FontSize(10));p.Header().Column(col=>{col.Item().AlignCenter().Text("КРАТКАЯ ВЕРСИЯ ТЕХНИЧЕСКОГО ЗАДАНИЯ").Bold().FontSize(16);col.Item().AlignCenter().Text(title).Bold().FontSize(13);});p.Content().PaddingVertical(15).Column(col=>{col.Spacing(6);col.Item().Text($"Исходный образец: {Text(template["source_file"])}");foreach(var section in template["sections"]?.AsArray().OfType<JsonObject>()??[]){var filled=(section["fields"]?.AsArray().OfType<JsonObject>()??[]).Where(f=>Filled(payload[Text(f["key"])]));if(!filled.Any())continue;col.Item().PaddingTop(8).Text(Text(section["title"])).Bold().FontSize(12);foreach(var field in filled)col.Item().Text($"{Text(field["label"])}: {Format(payload[Text(field["key"])])}");}col.Item().PaddingTop(10).Text($"Готовность: {readiness}%").Bold();foreach(var r in risks)col.Item().Text($"• {Severity(r.Severity)}: {r.Message}");});p.Footer().AlignCenter().Text(x=>{x.Span("ПРОСТОР · страница ");x.CurrentPageNumber();});})).GeneratePdf(path);
    }

    private static void WriteCalendar(string path,string title,JsonObject payload,CostEstimate estimate)
    {
        using var wb=new XLWorkbook();
        var ws=wb.AddWorksheet("Календарный план");

        var dark=XLColor.FromHtml("173B5D");
        var blue=XLColor.FromHtml("0F79BE");
        var light=XLColor.FromHtml("EAF3F9");
        var line=XLColor.FromHtml("C9D7E3");
        var pale=XLColor.FromHtml("F7FAFC");

        ws.Cell("A1").Value="Приложение №2";
        ws.Range("A1:H1").Merge();
        ws.Cell("A1").Style.Font.FontSize=9;
        ws.Cell("A1").Style.Font.FontColor=XLColor.FromHtml("64788A");
        ws.Cell("A1").Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Right;

        ws.Cell("A3").Value="КАЛЕНДАРНЫЙ ПЛАН";
        ws.Range("A3:H3").Merge();
        ws.Cell("A3").Style.Font.Bold=true;
        ws.Cell("A3").Style.Font.FontSize=16;
        ws.Cell("A3").Style.Font.FontColor=dark;
        ws.Cell("A3").Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Center;

        ws.Cell("A4").Value=$"к техническому заданию «{title}»";
        ws.Range("A4:H4").Merge();
        ws.Cell("A4").Style.Font.FontSize=11;
        ws.Cell("A4").Style.Font.FontColor=XLColor.FromHtml("526B7E");
        ws.Cell("A4").Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Center;

        var customer=First(payload,"customer_full_name","customer_short_name");
        var contractor=First(payload,"contractor_full_name","contractor_name","contractor_short_name");
        var objectName=First(payload,"object_name","field_name");
        var location=First(payload,"document_work_location","work_location");
        var start=Date(payload["start_date"])??DateOnly.FromDateTime(DateTime.Today);
        var stages=Values(payload["selected_stages"]);
        if(stages.Count==0)stages=["Выполнение работ согласно техническому заданию"];
        var end=Date(payload["end_date"])??start.AddDays(Math.Max(14,stages.Count*10));
        if(end<=start)end=start.AddDays(Math.Max(14,stages.Count*10));

        var meta=new[]{
            ("Заказчик",customer),
            ("Исполнитель",contractor),
            ("Объект работ",objectName),
            ("Место выполнения",location)
        };
        var mr=6;
        foreach(var item in meta.Where(x=>!string.IsNullOrWhiteSpace(x.Item2)))
        {
            ws.Cell(mr,1).Value=item.Item1;
            ws.Range(mr,1,mr,2).Merge();
            ws.Cell(mr,1).Style.Font.Bold=true;
            ws.Cell(mr,1).Style.Font.FontColor=dark;
            ws.Cell(mr,3).Value=item.Item2;
            ws.Range(mr,3,mr,8).Merge();
            ws.Range(mr,1,mr,8).Style.Fill.BackgroundColor=mr%2==0?pale:XLColor.White;
            mr++;
        }
        ws.Cell(mr,1).Value="Общий срок";
        ws.Range(mr,1,mr,2).Merge();
        ws.Cell(mr,1).Style.Font.Bold=true;
        ws.Cell(mr,1).Style.Font.FontColor=dark;
        ws.Cell(mr,3).Value=$"{start:dd.MM.yyyy} — {end:dd.MM.yyyy}";
        ws.Range(mr,3,mr,5).Merge();
        ws.Cell(mr,6).Value="Стоимость, ₽";
        ws.Cell(mr,6).Style.Font.Bold=true;
        ws.Cell(mr,6).Style.Font.FontColor=dark;
        ws.Cell(mr,7).Value=estimate.ExpectedAmount;
        ws.Range(mr,7,mr,8).Merge();
        ws.Cell(mr,7).Style.NumberFormat.Format="#,##0 \"₽\"";
        ws.Range(mr,1,mr,8).Style.Fill.BackgroundColor=light;

        var headerRow=mr+2;
        var headers=new[]{"№","Этап / содержание работ","Начало","Окончание","Длительность, дн.","Результат этапа","Доля, %","Стоимость, ₽"};
        for(var h=0;h<headers.Length;h++)ws.Cell(headerRow,h+1).Value=headers[h];
        var header=ws.Range(headerRow,1,headerRow,8);
        header.Style.Font.Bold=true;
        header.Style.Font.FontColor=XLColor.White;
        header.Style.Fill.BackgroundColor=dark;
        header.Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Center;
        header.Style.Alignment.Vertical=XLAlignmentVerticalValues.Center;
        header.Style.Alignment.WrapText=true;
        header.Style.Border.BottomBorder=XLBorderStyleValues.Thin;
        header.Style.Border.BottomBorderColor=line;
        ws.Row(headerRow).Height=32;

        var totalDays=Math.Max(stages.Count,end.DayNumber-start.DayNumber);
        var baseDays=totalDays/stages.Count;
        var extraDays=totalDays%stages.Count;
        var cur=start;
        decimal allocated=0;
        var resultText=First(payload,"deliverables","expected_results","result_requirements");
        for(var i=0;i<stages.Count;i++)
        {
            var days=Math.Max(1,baseDays+(i<extraDays?1:0));
            var finish=i==stages.Count-1?end:cur.AddDays(days);
            var duration=Math.Max(1,finish.DayNumber-cur.DayNumber);
            var stageCost=i==stages.Count-1
                ? estimate.ExpectedAmount-allocated
                : Math.Round((estimate.ExpectedAmount/stages.Count)/1000m,MidpointRounding.AwayFromZero)*1000m;
            allocated+=stageCost;
            var r=headerRow+1+i;
            ws.Cell(r,1).Value=i+1;
            ws.Cell(r,2).Value=stages[i];
            ws.Cell(r,3).Value=cur.ToDateTime(TimeOnly.MinValue);
            ws.Cell(r,4).Value=finish.ToDateTime(TimeOnly.MinValue);
            ws.Cell(r,5).Value=duration;
            ws.Cell(r,6).Value=!string.IsNullOrWhiteSpace(resultText)?resultText:$"Результат выполнения этапа «{stages[i]}»";
            ws.Cell(r,7).Value=estimate.ExpectedAmount>0?stageCost/estimate.ExpectedAmount:0;
            ws.Cell(r,8).Value=stageCost;
            ws.Range(r,1,r,8).Style.Fill.BackgroundColor=i%2==0?XLColor.White:pale;
            ws.Range(r,1,r,8).Style.Border.BottomBorder=XLBorderStyleValues.Hair;
            ws.Range(r,1,r,8).Style.Border.BottomBorderColor=line;
            ws.Range(r,1,r,8).Style.Alignment.Vertical=XLAlignmentVerticalValues.Top;
            ws.Range(r,1,r,8).Style.Alignment.WrapText=true;
            ws.Cell(r,3).Style.DateFormat.Format="dd.MM.yyyy";
            ws.Cell(r,4).Style.DateFormat.Format="dd.MM.yyyy";
            ws.Cell(r,7).Style.NumberFormat.Format="0.0%";
            ws.Cell(r,8).Style.NumberFormat.Format="#,##0 \"₽\"";
            cur=finish;
        }

        var totalRow=headerRow+stages.Count+1;
        ws.Range(totalRow,1,totalRow,6).Merge();
        ws.Cell(totalRow,1).Value="ИТОГО ПО КАЛЕНДАРНОМУ ПЛАНУ";
        ws.Cell(totalRow,1).Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Right;
        ws.Cell(totalRow,7).Value=1;
        ws.Cell(totalRow,7).Style.NumberFormat.Format="0%";
        ws.Cell(totalRow,8).Value=estimate.ExpectedAmount;
        ws.Cell(totalRow,8).Style.NumberFormat.Format="#,##0 \"₽\"";
        ws.Range(totalRow,1,totalRow,8).Style.Font.Bold=true;
        ws.Range(totalRow,1,totalRow,8).Style.Fill.BackgroundColor=light;
        ws.Range(totalRow,1,totalRow,8).Style.Border.TopBorder=XLBorderStyleValues.Medium;
        ws.Range(totalRow,1,totalRow,8).Style.Border.TopBorderColor=blue;

        var noteRow=totalRow+2;
        ws.Cell(noteRow,1).Value="Примечание";
        ws.Cell(noteRow,1).Style.Font.Bold=true;
        ws.Cell(noteRow,2).Value="Стоимость этапов распределена по общей ориентировочной стоимости ТЗ. Конкретные сроки этапов могут уточняться сторонами без изменения общего срока выполнения работ.";
        ws.Range(noteRow,2,noteRow,8).Merge();
        ws.Range(noteRow,1,noteRow,8).Style.Font.FontSize=9;
        ws.Range(noteRow,1,noteRow,8).Style.Font.FontColor=XLColor.FromHtml("607588");
        ws.Range(noteRow,1,noteRow,8).Style.Alignment.WrapText=true;

        var sig=noteRow+3;
        ws.Range(sig,1,sig,3).Merge();ws.Cell(sig,1).Value="ЗАКАЗЧИК";
        ws.Range(sig,6,sig,8).Merge();ws.Cell(sig,6).Value="ИСПОЛНИТЕЛЬ";
        ws.Cell(sig,1).Style.Font.Bold=true;ws.Cell(sig,6).Style.Font.Bold=true;
        var customerSignatory=First(payload,"customer_signatory_name");
        var contractorSignatory=First(payload,"contractor_signatory_name");
        ws.Range(sig+2,1,sig+2,3).Merge();ws.Cell(sig+2,1).Value=$"________________ / {(string.IsNullOrWhiteSpace(customerSignatory)?"________________":customerSignatory)}";
        ws.Range(sig+2,6,sig+2,8).Merge();ws.Cell(sig+2,6).Value=$"________________ / {(string.IsNullOrWhiteSpace(contractorSignatory)?"________________":contractorSignatory)}";

        ws.SheetView.FreezeRows(headerRow);
        ws.Column(1).Width=5;
        ws.Column(2).Width=34;
        ws.Columns(3,4).Width=13;
        ws.Column(5).Width=15;
        ws.Column(6).Width=34;
        ws.Column(7).Width=10;
        ws.Column(8).Width=18;
        ws.RangeUsed().Style.Font.FontName="Arial";
        ws.RangeUsed().Style.Alignment.Vertical=XLAlignmentVerticalValues.Top;
        ws.RangeUsed().Style.Alignment.WrapText=true;
        wb.SaveAs(path);
    }

    private static void WriteEstimate(string path,string title,CostEstimate e)
    {
        using var wb=new XLWorkbook();
        var ws=wb.AddWorksheet("Расчёт стоимости");
        var dark=XLColor.FromHtml("173B5D");
        var blue=XLColor.FromHtml("0F79BE");
        var light=XLColor.FromHtml("EAF3F9");
        var pale=XLColor.FromHtml("F7FAFC");
        var line=XLColor.FromHtml("CAD8E3");

        ws.Cell("A1").Value="Приложение №3";
        ws.Range("A1:G1").Merge();
        ws.Cell("A1").Style.Font.FontSize=9;
        ws.Cell("A1").Style.Font.FontColor=XLColor.FromHtml("64788A");
        ws.Cell("A1").Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Right;

        ws.Cell("A3").Value="ОРИЕНТИРОВОЧНЫЙ РАСЧЁТ СТОИМОСТИ";
        ws.Range("A3:G3").Merge();
        ws.Cell("A3").Style.Font.Bold=true;
        ws.Cell("A3").Style.Font.FontSize=16;
        ws.Cell("A3").Style.Font.FontColor=dark;
        ws.Cell("A3").Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Center;
        ws.Cell("A4").Value=title;
        ws.Range("A4:G4").Merge();
        ws.Cell("A4").Style.Font.FontSize=11;
        ws.Cell("A4").Style.Font.FontColor=XLColor.FromHtml("526B7E");
        ws.Cell("A4").Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Center;

        ws.Range("A6:G6").Merge();
        ws.Cell("A6").Value="СВОДНАЯ ОЦЕНКА";
        ws.Cell("A6").Style.Font.Bold=true;
        ws.Cell("A6").Style.Font.FontColor=XLColor.White;
        ws.Cell("A6").Style.Fill.BackgroundColor=dark;

        var summaryLabels=new[]{"Минимальная оценка","Ожидаемая стоимость","Максимальная оценка"};
        var summaryValues=new[]{e.MinAmount,e.ExpectedAmount,e.MaxAmount};
        for(var i=0;i<3;i++)
        {
            var c=1+i*2;
            ws.Cell(7,c).Value=summaryLabels[i];
            ws.Cell(7,c).Style.Font.FontSize=9;
            ws.Cell(7,c).Style.Font.FontColor=XLColor.FromHtml("607588");
            ws.Cell(8,c).Value=summaryValues[i];
            ws.Cell(8,c).Style.Font.Bold=true;
            ws.Cell(8,c).Style.Font.FontSize=i==1?15:13;
            ws.Cell(8,c).Style.Font.FontColor=i==1?blue:dark;
            ws.Cell(8,c).Style.NumberFormat.Format="#,##0 \"₽\"";
            ws.Range(7,c,7,c+1).Merge();
            ws.Range(8,c,8,c+1).Merge();
        }

        var headerRow=11;
        var headers=new[]{"№","Наименование позиции","Ед. изм.","Количество","Цена за ед., ₽","Сумма, ₽","Основание"};
        for(var h=0;h<headers.Length;h++)ws.Cell(headerRow,h+1).Value=headers[h];
        var head=ws.Range(headerRow,1,headerRow,7);
        head.Style.Font.Bold=true;
        head.Style.Font.FontColor=XLColor.White;
        head.Style.Fill.BackgroundColor=dark;
        head.Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Center;
        head.Style.Alignment.Vertical=XLAlignmentVerticalValues.Center;
        head.Style.Alignment.WrapText=true;
        ws.Row(headerRow).Height=32;

        var row=headerRow+1;
        var n=1;
        foreach(var x in e.LineItems)
        {
            ws.Cell(row,1).Value=n++;
            ws.Cell(row,2).Value=x.Name;
            ws.Cell(row,3).Value=x.Unit;
            ws.Cell(row,4).Value=x.Quantity;
            ws.Cell(row,5).Value=x.UnitPrice;
            ws.Cell(row,6).Value=x.Amount;
            ws.Cell(row,7).Value=x.Comment;
            ws.Cell(row,4).Style.NumberFormat.Format="0.##";
            ws.Range(row,5,row,6).Style.NumberFormat.Format="#,##0 \"₽\"";
            ws.Range(row,1,row,7).Style.Fill.BackgroundColor=row%2==0?XLColor.White:pale;
            ws.Range(row,1,row,7).Style.Border.BottomBorder=XLBorderStyleValues.Hair;
            ws.Range(row,1,row,7).Style.Border.BottomBorderColor=line;
            row++;
        }

        var directSubtotal=e.LineItems.Sum(x=>x.Amount);
        ws.Range(row,1,row,5).Merge();
        ws.Cell(row,1).Value="Промежуточный итог по работам и услугам";
        ws.Cell(row,1).Style.Alignment.Horizontal=XLAlignmentHorizontalValues.Right;
        ws.Cell(row,6).Value=directSubtotal;
        ws.Cell(row,6).Style.NumberFormat.Format="#,##0 \"₽\"";
        ws.Range(row,1,row,7).Style.Font.Bold=true;
        ws.Range(row,1,row,7).Style.Fill.BackgroundColor=light;
        row+=2;

        if(e.Factors.Count>0)
        {
            ws.Range(row,1,row,7).Merge();
            ws.Cell(row,1).Value="КОРРЕКТИРУЮЩИЕ ФАКТОРЫ";
            ws.Cell(row,1).Style.Font.Bold=true;
            ws.Cell(row,1).Style.Font.FontColor=XLColor.White;
            ws.Cell(row,1).Style.Fill.BackgroundColor=blue;
            row++;
            ws.Cell(row,1).Value="№";
            ws.Cell(row,2).Value="Фактор";
            ws.Cell(row,3).Value="Коэффициент";
            ws.Cell(row,4).Value="Доплата, ₽";
            ws.Cell(row,5).Value="Основание";
            ws.Range(row,5,row,7).Merge();
            ws.Range(row,1,row,7).Style.Font.Bold=true;
            ws.Range(row,1,row,7).Style.Fill.BackgroundColor=light;
            row++;
            var factorNumber=1;
            foreach(var x in e.Factors)
            {
                ws.Cell(row,1).Value=factorNumber++;
                ws.Cell(row,2).Value=x.Name;
                ws.Cell(row,3).Value=x.Coefficient;
                ws.Cell(row,3).Style.NumberFormat.Format="0.0%";
                ws.Cell(row,4).Value=x.Amount;
                ws.Cell(row,4).Style.NumberFormat.Format="#,##0 \"₽\"";
                ws.Cell(row,5).Value=x.Reason;
                ws.Range(row,5,row,7).Merge();
                ws.Range(row,1,row,7).Style.Border.BottomBorder=XLBorderStyleValues.Hair;
                ws.Range(row,1,row,7).Style.Border.BottomBorderColor=line;
                row++;
            }
        }

        var factorTotal=e.Factors.Sum(x=>x.Amount);
        row++;
        ws.Range(row,1,row,5).Merge();
        ws.Cell(row,1).Value="Корректировки, всего";
        ws.Cell(row,6).Value=factorTotal;
        ws.Cell(row,6).Style.NumberFormat.Format="#,##0 \"₽\"";
        ws.Range(row,1,row,7).Style.Font.Bold=true;
        row++;
        ws.Range(row,1,row,5).Merge();
        ws.Cell(row,1).Value="ИТОГОВАЯ ОРИЕНТИРОВОЧНАЯ СТОИМОСТЬ";
        ws.Cell(row,6).Value=e.ExpectedAmount;
        ws.Cell(row,6).Style.NumberFormat.Format="#,##0 \"₽\"";
        ws.Range(row,1,row,7).Style.Font.Bold=true;
        ws.Range(row,1,row,7).Style.Font.FontSize=12;
        ws.Range(row,1,row,7).Style.Fill.BackgroundColor=light;
        ws.Range(row,1,row,7).Style.Border.TopBorder=XLBorderStyleValues.Medium;
        ws.Range(row,1,row,7).Style.Border.TopBorderColor=blue;

        row+=2;
        ws.Cell(row,1).Value="Диапазон оценки";
        ws.Cell(row,1).Style.Font.Bold=true;
        ws.Cell(row,2).Value=$"{Money(e.MinAmount)} ₽ — {Money(e.MaxAmount)} ₽";
        ws.Range(row,2,row,7).Merge();
        row++;
        ws.Cell(row,1).Value="Методика";
        ws.Cell(row,1).Style.Font.Bold=true;
        ws.Cell(row,2).Value=e.Basis;
        ws.Range(row,2,row,7).Merge();
        row++;
        ws.Cell(row,1).Value="Статус оценки";
        ws.Cell(row,1).Style.Font.Bold=true;
        ws.Cell(row,2).Value=e.Disclaimer;
        ws.Range(row,2,row,7).Merge();
        ws.Range(row-2,1,row,7).Style.Font.FontSize=9;
        ws.Range(row-2,1,row,7).Style.Font.FontColor=XLColor.FromHtml("607588");

        ws.SheetView.FreezeRows(headerRow);
        ws.Column(1).Width=5;
        ws.Column(2).Width=38;
        ws.Column(3).Width=12;
        ws.Column(4).Width=12;
        ws.Column(5).Width=17;
        ws.Column(6).Width=18;
        ws.Column(7).Width=42;
        ws.RangeUsed().Style.Font.FontName="Arial";
        ws.RangeUsed().Style.Alignment.Vertical=XLAlignmentVerticalValues.Top;
        ws.RangeUsed().Style.Alignment.WrapText=true;

        if(e.Sources.Count>0)
        {
            var src=wb.AddWorksheet("Основание оценки");
            src.Cell("A1").Value="ОСНОВАНИЕ ОЦЕНКИ";
            src.Range("A1:D1").Merge();
            src.Cell("A1").Style.Font.Bold=true;
            src.Cell("A1").Style.Font.FontSize=15;
            src.Cell("A1").Style.Font.FontColor=dark;
            var sourceHeaders=new[]{"Источник","Организация / площадка","Ориентир, ₽","Примечание"};
            for(var i=0;i<sourceHeaders.Length;i++)src.Cell(3,i+1).Value=sourceHeaders[i];
            src.Range("A3:D3").Style.Font.Bold=true;
            src.Range("A3:D3").Style.Font.FontColor=XLColor.White;
            src.Range("A3:D3").Style.Fill.BackgroundColor=dark;
            var sr=4;
            foreach(var x in e.Sources)
            {
                src.Cell(sr,1).Value=x.Title;
                src.Cell(sr,2).Value=x.Source;
                if(x.Amount.HasValue)src.Cell(sr,3).Value=x.Amount.Value;
                src.Cell(sr,3).Style.NumberFormat.Format="#,##0 \"₽\"";
                src.Cell(sr,4).Value=x.Note;
                src.Range(sr,1,sr,4).Style.Fill.BackgroundColor=sr%2==0?XLColor.White:pale;
                sr++;
            }
            src.Column(1).Width=36;src.Column(2).Width=28;src.Column(3).Width=18;src.Column(4).Width=58;
            src.RangeUsed().Style.Font.FontName="Arial";
            src.RangeUsed().Style.Alignment.Vertical=XLAlignmentVerticalValues.Top;
            src.RangeUsed().Style.Alignment.WrapText=true;
        }

        wb.SaveAs(path);
    }

    private string? SourcePath(JsonObject template)
    {
        var file=Text(template["source_file"]);
        if(string.IsNullOrWhiteSpace(file))return null;
        var sourceRoot=Path.GetFullPath(Path.Combine(_dataDir,"source"));
        var candidate=Path.GetFullPath(Path.Combine(sourceRoot,file));
        if(!candidate.StartsWith(sourceRoot+Path.DirectorySeparatorChar,StringComparison.Ordinal)&&candidate!=sourceRoot)throw new InvalidDataException("Некорректный путь исходного образца.");
        return candidate;
    }

    private string EnsureDir(){Directory.CreateDirectory(_dir);return _dir;}
    private static string Token()=>Guid.NewGuid().ToString("N")[..8];
    private static string Safe(string s){var clean=string.Concat((s??"ТЗ").Select(ch=>Path.GetInvalidFileNameChars().Contains(ch)?'_':ch)).Replace(' ','_');if(string.IsNullOrWhiteSpace(clean))clean="ТЗ";return clean.Length>60?clean[..60]:clean;}
    private static List<Risk> Risks(JsonArray? a)=>a?.OfType<JsonObject>().Select(x=>new Risk(Text(x["id"]),Text(x["severity"]),Text(x["message"]))).ToList()??[];
    private static bool Filled(JsonNode? n)=>n switch{null=>false,JsonValue v when v.TryGetValue<string>(out var s)=>!string.IsNullOrWhiteSpace(s),JsonArray a=>a.Count>0,_=>true};
    private static string Text(JsonNode? n)=>n is JsonValue v&&v.TryGetValue<string>(out var s)?s??"":n?.ToJsonString().Trim('"')??"";
    private static string First(JsonObject payload,params string[] keys){foreach(var key in keys){var s=Text(payload[key]);if(!string.IsNullOrWhiteSpace(s))return s;}return string.Empty;}
    private static string Format(JsonNode? n)=>n switch{JsonArray a=>string.Join("; ",a.Select(Text)),JsonValue v when v.TryGetValue<bool>(out var b)=>b?"Да":"Нет",_=>Text(n)};
    private static List<string> Values(JsonNode? n)=>n is JsonArray a?a.Select(Text).Where(x=>x.Length>0).ToList():[];
    private static int Int(JsonNode? n)=>n is JsonValue v&&v.TryGetValue<int>(out var i)?i:0;
    private static decimal Decimal(JsonNode? n)=>n is JsonValue v&&v.TryGetValue<decimal>(out var d)?d:0;
    private static DateOnly? Date(JsonNode? n)=>DateOnly.TryParse(Text(n),out var d)?d:null;
    private static string DateText(JsonNode? n)=>Date(n)?.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture)??Text(n);
    private static string Money(decimal x)=>x.ToString("N0",CultureInfo.GetCultureInfo("ru-RU"));
    private static string Severity(string s)=>s switch{"blocker"=>"блокирующий","high"=>"высокий","medium"=>"средний","low"=>"низкий",_=>"риск"};
}
