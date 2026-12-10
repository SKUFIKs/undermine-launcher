using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests
{
    public class StatusTextLocalizerTests
    {
        [Theory]
        [InlineData("Checking local files 100/4139...", "Проверка локальных файлов 100/4139...")]
        [InlineData("Local check complete: 4139/4139", "Проверка локальных файлов завершена: 4139/4139")]
        [InlineData("Downloading chunks: 18 (129,6 MB)...", "Загрузка чанков: 18 (129,6 MB)...")]
        [InlineData("Downloading chunks: 100/3801", "Загрузка чанков: 100/3801")]
        [InlineData("Downloaded chunks: 129,6 MB / 129,6 MB at 2,6 MB/s", "Чанки загружены: 129,6 MB / 129,6 MB at 2,6 MB/s")]
        [InlineData("Downloading files: 338 (1,1 GB)...", "Загрузка файлов: 338 (1,1 GB)...")]
        [InlineData("Downloaded 338/338 (1,1 GB) at 4,7 MB/s", "Загружено 338/338 (1,1 GB) at 4,7 MB/s")]
        [InlineData("Removing obsolete files: 12...", "Удаление устаревших файлов: 12...")]
        [InlineData("Files synchronized.", "Файлы синхронизированы.")]
        public void LocalizesSyncStatuses(string input, string expected)
        {
            Assert.Equal(expected, StatusTextLocalizer.Localize(input));
        }
    }
}
