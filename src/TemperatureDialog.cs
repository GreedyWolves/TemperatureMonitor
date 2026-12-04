using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;

namespace TemperatureMonitor
{
    /// <summary>
    /// Natywne okno historii temperatur (GuiDialog) – następca TemperatureImGuiDialog.
    /// Układ: nagłówek z wyborem roku, lewy panel = 12 miesięcy, prawy panel = dni wybranego miesiąca.
    /// Każda zmiana (rok, miesiąc, tryb szklarniowy) przebudowuje całe okno – przy kilkudziesięciu
    /// elementach to niezauważalne, a kod jest dużo prostszy niż aktualizacja pojedynczych elementów.
    /// </summary>
    public class TemperatureDialog : GuiDialog
    {
        // --- Stałe układu (rozmiary "bez skali" – gra przemnoży je przez ustawienie GUI scale) ---
        private const int MonthsPerYear = 12;
        private const int MaxVisibleDays = 12;      // więcej dni wymaga przewijania (krok 3)
        private const double RowHeight = 25;
        private const double PanelWidth = 280;
        private const double PanelGap = 15;
        private const double HeaderHeight = 30;
        private const double PanelPadding = 5;

        // Kolumny wewnątrz panelu: [nazwa] [min] [max]
        private const double NameColX = PanelPadding;
        private const double NameColWidth = 130;
        private const double MinColX = 140;
        private const double MaxColX = 210;
        private const double ValueColWidth = 60;
        // Pasek przewijania w panelu dni (wewnątrz ramki, jak w podręczniku gry)
                // Panel dni jest szerszy – mieści wartości z poprzedniego roku
        private const double DaysPanelWidth = 400;
        private const double ScrollbarWidth = 20;
        private const double PrevValueGap = 5;   // odstęp między wartością a nawiasem z poprzedniego roku

        // Kolumny panelu dni: [dzień] [min] [(min rok-1)] [maks] [(maks rok-1)]
        private const double DayMinColX = 60;
        private const double DayPrevMinColX = DayMinColX + ValueColWidth + PrevValueGap;
        private const double DayMaxColX = DayPrevMinColX + ValueColWidth + 15;
        private const double DayPrevMaxColX = DayMaxColX + ValueColWidth + PrevValueGap;
        // Przesunięcie tekstu w dół, żeby był wyrównany z przyciskami w tym samym wierszu
        private const double TextOffsetY = 4;

        private const float GreenhouseBonus = 5f;

        private readonly Translation translation;
        private readonly ClientSettings settings;

        // Dane z serwera: { "rok": { min, max, months: { "MM": { min, max, days: { "DD": { min, max } } } } } }
        private JObject temperatureData = new JObject();

        private int selectedYear;
        private int selectedMonth;
        // Przewijana zawartość listy dni – przesuwamy ją przy ruchu paska
        private ElementBounds? daysContentBounds;

        // Skrót Alt+T obsługuje TemperatureMonitorSystem, więc okno nie rejestruje własnego
        public override string ToggleKeyCombinationCode => null!;

        public TemperatureDialog(ICoreClientAPI capi, Translation translation) : base(capi)
        {
            this.translation = translation;
            settings = ClientSettings.Load(capi);
        }

        /// <summary>
        /// Wczytuje dane z serwera, wybiera domyślny rok/miesiąc i otwiera okno.
        /// </summary>
        public void ShowDialog(string jsonData)
        {
            try
            {
                temperatureData = string.IsNullOrEmpty(jsonData) ? new JObject() : JObject.Parse(jsonData);
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[TemperatureMonitor] Error parsing temperature data: {ex.Message}");
                temperatureData = new JObject();
            }

            SelectInitialYearAndMonth();
            ComposeDialog();
            if (!IsOpened()) TryOpen();
        }

        #region Wybór roku i miesiąca

        /// <summary>
        /// Domyślnie bieżący rok i miesiąc z kalendarza gry. Jeśli dla nich nie ma danych –
        /// najnowszy rok i ostatni miesiąc z danymi.
        /// </summary>
        private void SelectInitialYearAndMonth()
        {
            List<int> years = GetNumberedKeys(temperatureData);
            int currentYear = capi.World.Calendar.Year;

            if (years.Contains(currentYear)) selectedYear = currentYear;
            else selectedYear = years.Count > 0 ? years.Max() : currentYear;

            SelectDefaultMonth(preferCurrentMonth: selectedYear == currentYear);
        }

        /// <summary>
        /// Wybiera miesiąc w aktualnie wybranym roku: bieżący (jeśli ma dane i preferCurrentMonth),
        /// w przeciwnym razie ostatni miesiąc z danymi.
        /// </summary>
        private void SelectDefaultMonth(bool preferCurrentMonth)
        {
            List<int> months = GetNumberedKeys(GetMonths(selectedYear));
            int currentMonth = capi.World.Calendar.Month; // 1-12

            if (preferCurrentMonth && months.Contains(currentMonth)) selectedMonth = currentMonth;
            else selectedMonth = months.Count > 0 ? months.Max() : currentMonth;
        }

        private bool ChangeYear(int year)
        {
            selectedYear = year;

            // Zostajemy przy tym samym miesiącu, jeśli nowy rok ma dla niego dane –
            // dzięki temu przyciski < > pozwalają porównać ten sam miesiąc rok do roku
            bool hasSameMonth = GetChild(GetMonths(year), selectedMonth) != null;
            if (!hasSameMonth)
            {
                SelectDefaultMonth(preferCurrentMonth: year == capi.World.Calendar.Year);
            }

            ComposeDialog();
            return true;
        }

        private void SelectMonth(int month)
        {
            selectedMonth = month;
            ComposeDialog();
        }

        private void OnGreenhouseToggled(bool on)
        {
            settings.GreenhouseMode = on;
            settings.Save(capi);
            ComposeDialog();
        }

        #endregion

        #region Budowa okna

        /// <summary>
        /// Buduje (lub przebudowuje) całe okno. Pozycje liczone są od lewego górnego rogu tła,
        /// a wiersze w panelach – od lewego górnego rogu panelu.
        /// </summary>
        private void ComposeDialog()
        {
            double top = GuiStyle.TitleBarHeight;
            double panelsTop = top + HeaderHeight + 10;
            double panelHeight = (MonthsPerYear + 1) * RowHeight + 2 * PanelPadding; // nagłówek + 12 wierszy
            double bottomTop = panelsTop + panelHeight + 10;
            double totalWidth = PanelWidth + PanelGap + DaysPanelWidth;

            // Sąsiednie lata z danymi (null = brak, wtedy nie pokazujemy przycisku)
            List<int> years = GetNumberedKeys(temperatureData);
            int? prevYear = years.Where(y => y < selectedYear).Select(y => (int?)y).Max();
            int? nextYear = years.Where(y => y > selectedYear).Select(y => (int?)y).Min();

            // Nagłówek: [<] Rok 6 [>]   Min ...  Max ...
            ElementBounds prevBounds = ElementBounds.Fixed(0, top, 30, HeaderHeight);
            ElementBounds yearTextBounds = ElementBounds.Fixed(40, top + 6, 80, HeaderHeight);
            ElementBounds nextBounds = ElementBounds.Fixed(125, top, 30, HeaderHeight);
            ElementBounds yearStatsBounds = ElementBounds.Fixed(170, top + 6, totalWidth - 170, HeaderHeight);

            // Panele
            ElementBounds monthsBounds = ElementBounds.Fixed(0, panelsTop, PanelWidth, panelHeight);
            ElementBounds daysBounds = ElementBounds.Fixed(PanelWidth + PanelGap, panelsTop, DaysPanelWidth, panelHeight);

            // Dół: przełącznik trybu szklarniowego
            ElementBounds switchBounds = ElementBounds.Fixed(0, bottomTop, 25, 25);
            ElementBounds switchLabelBounds = ElementBounds.Fixed(35, bottomTop + 4, 400, 25);
            ElementBounds greenhouseHintBounds = ElementBounds.Fixed(35, bottomTop, 250, 25);

            ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bgBounds.BothSizing = ElementSizing.FitToChildren;
            bgBounds.WithChildren(prevBounds, yearTextBounds, nextBounds, yearStatsBounds,
                monthsBounds, daysBounds, switchBounds, switchLabelBounds, greenhouseHintBounds);

            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

            JObject? yearData = GetChild(temperatureData, selectedYear);
            string yearStats = $"{translation.Get("min_temp")} {FormatTemperature(GetValue(yearData, "min"))}" +
                               $"     {translation.Get("max_temp")} {FormatTemperature(GetValue(yearData, "max"))}";

            GuiComposer composer = capi.Gui.CreateCompo("temperaturemonitor-history", dialogBounds)
                .AddShadedDialogBG(bgBounds)
                .AddDialogTitleBar(translation.Get("temperature_history"), () => TryClose())
                .AddStaticText($"{translation.Get("year")} {selectedYear}", CairoFont.WhiteSmallText(), yearTextBounds)
                .AddStaticText(yearStats, CairoFont.WhiteSmallText(), yearStatsBounds)
                .AddInset(monthsBounds)
                .AddInset(daysBounds)
                .AddSwitch(OnGreenhouseToggled, switchBounds, "greenhouseSwitch", 25)
                .AddStaticText(translation.Get("greenhouse_mode"), CairoFont.WhiteSmallText(), switchLabelBounds)
                .AddHoverText(translation.Get("greenhouse_tooltip"), CairoFont.WhiteSmallText(), 300, greenhouseHintBounds);

            // Przyciski lat tylko wtedy, gdy jest dokąd przejść
            if (prevYear != null)
            {
                int target = prevYear.Value;
                composer.AddSmallButton("<", () => ChangeYear(target), prevBounds);
            }
            if (nextYear != null)
            {
                int target = nextYear.Value;
                composer.AddSmallButton(">", () => ChangeYear(target), nextBounds);
            }

            AddMonthRows(composer, monthsBounds);
            AddDayRows(composer, daysBounds);

            // Najpierw budujemy nowe okno, dopiero potem zwalniamy stare
            GuiComposer? oldComposer = SingleComposer;
            SingleComposer = composer.Compose();
            oldComposer?.Dispose();

            // Stan elementów ustawiamy po Compose (sprawdzamy, czy elementy istnieją)
            GuiElementSwitch? greenhouseSwitch = SingleComposer.GetSwitch("greenhouseSwitch");
            if (greenhouseSwitch != null) greenhouseSwitch.On = settings.GreenhouseMode;

            GuiElementToggleButton? selectedMonthButton = SingleComposer.GetToggleButton(MonthKey(selectedMonth));
            if (selectedMonthButton != null) selectedMonthButton.On = true;

            // Pasek przewijania istnieje tylko, gdy dni nie mieszczą się w panelu
            GuiElementScrollbar? daysScrollbar = SingleComposer.GetScrollbar("daysScrollbar");
            if (daysScrollbar != null && daysContentBounds != null)
            {
                daysScrollbar.SetHeights((float)(MaxVisibleDays * RowHeight), (float)daysContentBounds.fixedHeight);
            }
        }

        /// <summary>
        /// Lewy panel: nagłówek + 12 miesięcy. Miesiące z danymi są przyciskami, bez danych – wyszarzonym tekstem.
        /// </summary>
        private void AddMonthRows(GuiComposer composer, ElementBounds panel)
        {
            AddHeaderRow(composer, panel, translation.Get("month"), MinColX, MaxColX);

            JObject? months = GetMonths(selectedYear);
            for (int month = 1; month <= MonthsPerYear; month++)
            {
                double y = PanelPadding + month * RowHeight;
                string name = translation.Get($"month_{month}");
                JObject? monthData = GetChild(months, month);

                if (monthData == null)
                {
                    composer.AddStaticText(name, MutedFont(), RowBounds(panel, NameColX, y + TextOffsetY, NameColWidth));
                    continue;
                }

                // Kopia zmiennej pętli – lambda musi "złapać" konkretny miesiąc
                int monthNumber = month;
                composer.AddToggleButton(name, CairoFont.WhiteSmallText(), _ => SelectMonth(monthNumber),
                    RowBounds(panel, NameColX, y, NameColWidth, RowHeight - 3), MonthKey(month));
                AddValueCells(composer, panel, y, monthData);
            }
        }

        /// <summary>
        /// Prawy panel: stały nagłówek + przewijana lista dni 1..DaysPerMonth.
        /// Obok bieżących wartości (szare, w nawiasie) te same dni z poprzedniego roku.
        /// Brak pomiaru = pusta komórka (np. gdy chunk z czujnikiem był nieaktywny).
        /// </summary>
        private void AddDayRows(GuiComposer composer, ElementBounds panel)
        {
            daysContentBounds = null;
            AddHeaderRow(composer, panel, translation.Get("day"), DayMinColX, DayMaxColX);

            JObject? days = GetDays(selectedYear, selectedMonth);
            JObject? prevDays = GetDays(selectedYear - 1, selectedMonth);

            if (days == null && prevDays == null)
            {
                composer.AddStaticText(translation.Get("no_data"), MutedFont(),
                    RowBounds(panel, NameColX, PanelPadding + RowHeight + TextOffsetY, DaysPanelWidth - 2 * PanelPadding));
                return;
            }

            // Szare nagłówki nad kolumnami z poprzedniego roku – tylko gdy są dane do porównania
            if (prevDays != null)
            {
                string prevYearLabel = $"({translation.Get("year")} {selectedYear - 1})";
                double headerY = PanelPadding + TextOffsetY;
                composer.AddStaticText(prevYearLabel, MutedFont(), RowBounds(panel, DayPrevMinColX, headerY, 70));
                composer.AddStaticText(prevYearLabel, MutedFont(), RowBounds(panel, DayPrevMaxColX, headerY, 70));
            }

            // Liczba dni z ustawień świata; gdyby w danych był dzień "dalej" (zmiana ustawienia) – pokaż i jego
            int lastDayInData = GetNumberedKeys(days).Concat(GetNumberedKeys(prevDays)).DefaultIfEmpty(0).Max();
            int dayCount = Math.Max(capi.World.Calendar.DaysPerMonth, lastDayInData);

            double listTop = PanelPadding + RowHeight;
            double visibleHeight = MaxVisibleDays * RowHeight;
            double contentHeight = dayCount * RowHeight;

            ElementBounds clipBounds = ElementBounds.Fixed(0, listTop, DaysPanelWidth - ScrollbarWidth - PanelPadding, visibleHeight);
            panel.WithChild(clipBounds);

            ElementBounds contentBounds = ElementBounds.Fixed(0, 0, clipBounds.fixedWidth, contentHeight);
            clipBounds.WithChild(contentBounds);
            daysContentBounds = contentBounds;

            composer.BeginClip(clipBounds);
            for (int day = 1; day <= dayCount; day++)
            {
                double y = (day - 1) * RowHeight + TextOffsetY;
                JObject? dayData = GetChild(days, day);
                JObject? prevDayData = GetChild(prevDays, day);

                // Numer dnia zawsze – widać, którego dnia brakuje
                composer.AddDynamicText(day.ToString(), CairoFont.WhiteSmallText(),
                    RowBounds(contentBounds, NameColX, y, DayMinColX - NameColX));

                // Bieżący rok (puste, jeśli brak pomiaru)
                AddDayCell(composer, contentBounds, FormatTemperatureOrNull(GetValue(dayData, "min"), "°C"), ValueFont(), DayMinColX, y);
                AddDayCell(composer, contentBounds, FormatTemperatureOrNull(GetValue(dayData, "max"), "°C"), ValueFont(), DayMaxColX, y);

                // Poprzedni rok – szare, w nawiasie, bez jednostki
                AddDayCell(composer, contentBounds, InParentheses(FormatTemperatureOrNull(GetValue(prevDayData, "min"), "")), MutedFont(), DayPrevMinColX, y);
                AddDayCell(composer, contentBounds, InParentheses(FormatTemperatureOrNull(GetValue(prevDayData, "max"), "")), MutedFont(), DayPrevMaxColX, y);
            }
            composer.EndClip();

            if (contentHeight > visibleHeight)
            {
                ElementBounds scrollbarBounds = ElementBounds.Fixed(DaysPanelWidth - ScrollbarWidth - PanelPadding, listTop, ScrollbarWidth, visibleHeight);
                panel.WithChild(scrollbarBounds);
                composer.AddVerticalScrollbar(OnDaysScrolled, scrollbarBounds, "daysScrollbar");
            }
        }

        /// <summary>Dodaje komórkę tylko wtedy, gdy jest co pokazać – brak danych = brak elementu.</summary>
        private static void AddDayCell(GuiComposer composer, ElementBounds parent, string? text, CairoFont font, double x, double y)
        {
            if (string.IsNullOrEmpty(text)) return;
            composer.AddDynamicText(text, font, RowBounds(parent, x, y, ValueColWidth));
        }

        private static string? InParentheses(string? text) => text == null ? null : $"({text})";
        /// <summary>
        /// Ruch paska: przesuwamy treść o wartość paska w górę i przeliczamy pozycje
        /// (CalcWorldBounds przelicza też wszystkie wiersze-dzieci).
        /// </summary>
        private void OnDaysScrolled(float value)
        {
            if (daysContentBounds == null) return;

            daysContentBounds.fixedY = -value;
            daysContentBounds.CalcWorldBounds();
        }
        /// <summary>Wiersz nagłówków kolumn: [pierwsza kolumna] [Min] [Max].</summary>
        private void AddHeaderRow(GuiComposer composer, ElementBounds panel, string firstColumn, double minColX, double maxColX)
        {
            double y = PanelPadding + TextOffsetY;
            composer.AddStaticText(firstColumn, HeaderFont(), RowBounds(panel, NameColX, y, NameColWidth));
            composer.AddStaticText(translation.Get("min_temp"), HeaderFont().WithOrientation(EnumTextOrientation.Right),
                RowBounds(panel, minColX, y, ValueColWidth));
            composer.AddStaticText(translation.Get("max_temp"), HeaderFont().WithOrientation(EnumTextOrientation.Right),
                RowBounds(panel, maxColX, y, ValueColWidth));
        }

        /// <summary>Kolumny Min i Max dla jednego wiersza (miesiąca lub dnia).</summary>
        private void AddValueCells(GuiComposer composer, ElementBounds panel, double y, JObject? node)
        {
            composer.AddStaticText(FormatTemperature(GetValue(node, "min")), ValueFont(),
                RowBounds(panel, MinColX, y + TextOffsetY, ValueColWidth));
            composer.AddStaticText(FormatTemperature(GetValue(node, "max")), ValueFont(),
                RowBounds(panel, MaxColX, y + TextOffsetY, ValueColWidth));
        }

        /// <summary>
        /// Tworzy granice elementu jako "dziecko" panelu – pozycja (x, y) jest liczona od rogu panelu.
        /// </summary>
        private static ElementBounds RowBounds(ElementBounds panel, double x, double y, double width, double height = RowHeight)
        {
            ElementBounds bounds = ElementBounds.Fixed(x, y, width, height);
            panel.WithChild(bounds);
            return bounds;
        }

        private static string MonthKey(int month) => $"month-{month}";

        #endregion

        #region Czcionki

        private static CairoFont ValueFont() => CairoFont.WhiteSmallText().WithOrientation(EnumTextOrientation.Right);

        private static CairoFont HeaderFont() => CairoFont.WhiteSmallText().WithColor(new double[] { 0.85, 0.75, 0.55, 1 });

        private static CairoFont MutedFont() => CairoFont.WhiteSmallText().WithColor(new double[] { 0.5, 0.5, 0.5, 1 });

        #endregion

        #region Dostęp do danych

        /// <summary>
        /// Zwraca posortowane numery kluczy obiektu. Serwer zapisuje klucze z zerami ("05"),
        /// więc porównujemy liczby, a nie teksty.
        /// </summary>
        private static List<int> GetNumberedKeys(JObject? parent)
        {
            var result = new List<int>();
            if (parent == null) return result;

            foreach (JProperty prop in parent.Properties())
            {
                if (int.TryParse(prop.Name, out int number)) result.Add(number);
            }
            result.Sort();
            return result;
        }

        /// <summary>Zwraca obiekt-dziecko o podanym numerze (np. miesiąc 5 dla klucza "05").</summary>
        private static JObject? GetChild(JObject? parent, int number)
        {
            if (parent == null) return null;

            foreach (JProperty prop in parent.Properties())
            {
                if (int.TryParse(prop.Name, out int n) && n == number) return prop.Value as JObject;
            }
            return null;
        }

        private JObject? GetMonths(int year) => GetChild(temperatureData, year)?["months"] as JObject;
        private JObject? GetDays(int year, int month) => GetChild(GetMonths(year), month)?["days"] as JObject;

        private static float GetValue(JObject? node, string key) => node?[key]?.Value<float>() ?? float.NaN;

                /// <summary>
        /// Formatuje temperaturę (z trybem szklarniowym) albo zwraca null przy braku danych.
        /// Wartości startowe serwera (float.MaxValue/MinValue) traktujemy jak brak danych.
        /// </summary>
        private string? FormatTemperatureOrNull(float temperature, string unit)
        {
            if (float.IsNaN(temperature) || Math.Abs(temperature) > 1000f) return null;

            float displayTemp = settings.GreenhouseMode ? temperature + GreenhouseBonus : temperature;
            return $"{displayTemp:F1}{unit}";
        }

        /// <summary>Wersja z jednostką i "N/A" przy braku danych – dla miesięcy i nagłówka roku.</summary>
        private string FormatTemperature(float temperature) => FormatTemperatureOrNull(temperature, "°C") ?? "N/A";

        #endregion
    }
}