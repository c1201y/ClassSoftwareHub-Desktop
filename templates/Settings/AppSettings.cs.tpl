// Insert inside AppSettings in Services/SettingsStore.cs.
[System.Text.Json.Serialization.JsonConverter(typeof(SampleFlagConverter))]
public bool SampleIncludeEmpty { get; set; } = false;
