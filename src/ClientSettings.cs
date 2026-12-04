using System;
using Vintagestory.API.Client;

namespace TemperatureMonitor
{
    /// <summary>
    /// Ustawienia po stronie klienta (np. tryb szklarniowy).
    /// Zapisywane standardowym mechanizmem gry w folderze ModConfig/temperaturemonitor_client.json.
    /// </summary>
    public class ClientSettings
    {
        // Stała nie jest serializowana przez Newtonsoft.Json – trafia do pliku tylko GreenhouseMode
        private const string FileName = "temperaturemonitor_client.json";

        /// <summary>Czy pokazywać temperatury podniesione o efekt szklarni (+5°C).</summary>
        public bool GreenhouseMode { get; set; } = false;

        /// <summary>
        /// Wczytuje ustawienia z dysku. Gdy pliku nie ma lub jest uszkodzony – zwraca ustawienia domyślne.
        /// </summary>
        public static ClientSettings Load(ICoreClientAPI capi)
        {
            try
            {
                // LoadModConfig zwraca null, jeśli plik jeszcze nie istnieje
                return capi.LoadModConfig<ClientSettings>(FileName) ?? new ClientSettings();
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[TemperatureMonitor] Error loading client settings: {ex.Message}");
                return new ClientSettings();
            }
        }

        /// <summary>
        /// Zapisuje bieżące ustawienia na dysk.
        /// </summary>
        public void Save(ICoreClientAPI capi)
        {
            try
            {
                capi.StoreModConfig(this, FileName);
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[TemperatureMonitor] Error saving client settings: {ex.Message}");
            }
        }
    }
}