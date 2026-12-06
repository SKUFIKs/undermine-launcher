using System;

namespace UnderMine.Services
{
    /// <summary>
    /// Maps stable English progress/log prefixes to short Russian status texts for the
    /// launcher footer. Kept free of Avalonia types so it can be unit tested.
    /// </summary>
    public static class StatusTextLocalizer
    {
        public static string Localize(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            text = text.Trim();

            if (text.StartsWith("Checking local files", StringComparison.OrdinalIgnoreCase))
                return "Проверка локальных файлов" + text["Checking local files".Length..];
            if (text.StartsWith("Local check complete", StringComparison.OrdinalIgnoreCase))
                return "Проверка локальных файлов завершена" + text["Local check complete".Length..];
            if (text.StartsWith("Downloading chunks", StringComparison.OrdinalIgnoreCase))
                return "Загрузка чанков" + text["Downloading chunks".Length..];
            if (text.StartsWith("Downloading files", StringComparison.OrdinalIgnoreCase))
                return "Загрузка файлов" + text["Downloading files".Length..];
            if (text.StartsWith("Downloading Java ", StringComparison.OrdinalIgnoreCase))
                return "Загрузка Java " + text["Downloading Java ".Length..];
            if (text.StartsWith("Downloading ", StringComparison.OrdinalIgnoreCase))
                return "Загрузка " + text["Downloading ".Length..];
            if (text.StartsWith("Downloaded chunks", StringComparison.OrdinalIgnoreCase))
                return "Чанки загружены" + text["Downloaded chunks".Length..];
            if (text.StartsWith("Downloaded ", StringComparison.OrdinalIgnoreCase))
                return "Загружено " + text["Downloaded ".Length..];
            if (text.StartsWith("Download complete", StringComparison.OrdinalIgnoreCase))
                return "Загрузка завершена" + text["Download complete".Length..];
            if (text.StartsWith("Extracting native libraries", StringComparison.OrdinalIgnoreCase))
                return "Извлечение нативных библиотек...";
            if (text.StartsWith("Extracted ", StringComparison.OrdinalIgnoreCase))
                return "Нативные библиотеки извлечены.";
            if (text.StartsWith("Preparing Java runtime", StringComparison.OrdinalIgnoreCase))
                return "Подготовка Java...";
            if (text.StartsWith("Verifying Java archive", StringComparison.OrdinalIgnoreCase))
                return "Проверка архива Java...";
            if (text.StartsWith("Extracting Java runtime", StringComparison.OrdinalIgnoreCase))
                return "Распаковка Java...";
            if (text.StartsWith("Launching Minecraft", StringComparison.OrdinalIgnoreCase))
                return "Запуск Minecraft...";
            if (text.StartsWith("Installation cancelled", StringComparison.OrdinalIgnoreCase))
                return "Установка отменена.";
            if (text.StartsWith("Sync completed", StringComparison.OrdinalIgnoreCase))
                return "Синхронизация завершена.";
            if (text.StartsWith("All files up to date", StringComparison.OrdinalIgnoreCase))
                return "Все файлы актуальны.";
            if (text.StartsWith("Files synchronized", StringComparison.OrdinalIgnoreCase))
                return "Файлы синхронизированы.";
            if (text.StartsWith("Removing obsolete files", StringComparison.OrdinalIgnoreCase))
                return "Удаление устаревших файлов" + text["Removing obsolete files".Length..];
            if (text.StartsWith("Removed obsolete files", StringComparison.OrdinalIgnoreCase))
                return "Устаревшие файлы удалены" + text["Removed obsolete files".Length..];
            if (text.StartsWith("Removing ", StringComparison.OrdinalIgnoreCase))
                return "Удаление " + text["Removing ".Length..];

            return text;
        }
    }
}
