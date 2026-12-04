using System;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;

namespace TemperatureMonitor
{
    /// <summary>
    /// Natywne okno historii temperatur (GuiDialog) – następca TemperatureImGuiDialog.
    /// Układ: nagłówek z wyborem roku, lewy panel = 12 miesięcy, prawy panel = dni wybranego miesiąca.
    /// </summary>
    public class TemperatureDialog : GuiDialog
    {
        // Stałe układu. Podajemy rozmiary "bez skali" – gra sama przemnoży je przez ustawienie GUI scale,
        // dlatego nie potrzebujemy już własnego suwaka rozmiaru czcionki.
        private const int MonthsPerYear = 12;
        private const double RowHeight = 25;
        private const double PanelWidth = 260;
        private const double PanelGap = 15;
        private const double HeaderHeight = 30;

        private readonly Translation translation;

        // Dane z serwera (ten sam JSON co w wersji ImGui)
        private JObject temperatureData = new JObject();

        // Aktualnie wybrany rok i miesiąc (domyślnie bieżące z kalendarza gry)
        private int selectedYear;
        private int selectedMonth;

        // Tymczasowo bez zapisu – trwałość ustawienia przeniesiemy w kolejnym kroku
        private bool greenhouseMode = false;

        // Skrót Alt+T obsługuje TemperatureMonitorSystem, więc okno nie rejestruje własnego
        public override string ToggleKeyCombinationCode => null!;

        public TemperatureDialog(ICoreClientAPI capi, Translation translation) : base(capi)
        {
            this.translation = translation;
        }

        /// <summary>
        /// Wczytuje dane z serwera, ustawia bieżący rok/miesiąc i otwiera okno.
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

            selectedYear = capi.World.Calendar.Year;
            selectedMonth = capi.World.Calendar.Month;

            ComposeDialog();
            if (!IsOpened()) TryOpen();
        }

        /// <summary>
        /// Buduje (lub przebudowuje) całe okno. Wszystkie pozycje liczone są od lewego górnego rogu tła.
        /// </summary>
        private void ComposeDialog()
        {
            double top = GuiStyle.TitleBarHeight;                       // pod paskiem tytułu
            double panelsTop = top + HeaderHeight + 10;                 // pod nagłówkiem roku
            double panelHeight = (MonthsPerYear + 1) * RowHeight;       // 12 miesięcy + wiersz nagłówków kolumn
            double bottomTop = panelsTop + panelHeight + 10;            // pod panelami

            // Nagłówek: [<]  Year 3  [>]
            ElementBounds prevBounds = ElementBounds.Fixed(0, top, 30, HeaderHeight);
            ElementBounds yearTextBounds = ElementBounds.Fixed(40, top + 6, 200, HeaderHeight);
            ElementBounds nextBounds = ElementBounds.Fixed(250, top, 30, HeaderHeight);

            // Dwa panele obok siebie, tej samej wysokości
            ElementBounds monthsBounds = ElementBounds.Fixed(0, panelsTop, PanelWidth, panelHeight);
            ElementBounds daysBounds = ElementBounds.Fixed(PanelWidth + PanelGap, panelsTop, PanelWidth, panelHeight);

            // Dół: przełącznik trybu szklarniowego + etykieta
            ElementBounds switchBounds = ElementBounds.Fixed(0, bottomTop, 25, 25);
            ElementBounds switchLabelBounds = ElementBounds.Fixed(35, bottomTop + 4, 400, 25);

            // Tło okna dopasowuje się do zawartości
            ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bgBounds.BothSizing = ElementSizing.FitToChildren;
            bgBounds.WithChildren(prevBounds, yearTextBounds, nextBounds, monthsBounds, daysBounds, switchBounds, switchLabelBounds);

            // Okno wyśrodkowane na ekranie
            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

            // Przy przebudowie zwalniamy poprzedni kompozytor
            SingleComposer?.Dispose();

            SingleComposer = capi.Gui.CreateCompo("temperaturemonitor-history", dialogBounds)
                .AddShadedDialogBG(bgBounds)
                .AddDialogTitleBar(translation.Get("temperature_history"), () => TryClose())
                .AddSmallButton("<", OnPrevYear, prevBounds)
                .AddStaticText($"{translation.Get("year")} {selectedYear}", CairoFont.WhiteSmallText(), yearTextBounds)
                .AddSmallButton(">", OnNextYear, nextBounds)
                .AddInset(monthsBounds)   // TODO krok 2: lista 12 miesięcy z min/max
                .AddInset(daysBounds)     // TODO krok 2: dni wybranego miesiąca
                .AddSwitch(OnGreenhouseToggled, switchBounds, "greenhouseSwitch", 25)
                .AddStaticText(translation.Get("greenhouse_mode"), CairoFont.WhiteSmallText(), switchLabelBounds)
                .Compose();

            // Ustaw stan przełącznika (sprawdzamy, czy element istnieje)
            GuiElementSwitch? greenhouseSwitch = SingleComposer.GetSwitch("greenhouseSwitch");
            if (greenhouseSwitch != null) greenhouseSwitch.On = greenhouseMode;
        }

        private bool OnPrevYear()
        {
            selectedYear--;
            ComposeDialog();
            return true;
        }

        private bool OnNextYear()
        {
            selectedYear++;
            ComposeDialog();
            return true;
        }

        private void OnGreenhouseToggled(bool on)
        {
            greenhouseMode = on;
            // TODO krok 2: przeliczyć wyświetlane wartości
        }
    }
}