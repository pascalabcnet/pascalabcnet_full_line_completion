using Xunit;

// Тесты меняют переменные окружения процесса (PABC_LLM_URL, PABC_FULLLINE_DIR),
// поэтому параллельный запуск классов отключён.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
