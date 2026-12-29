using JobBank1111.Infrastructure;

namespace JobBank1111.Job.WebAPI;
// 一個環境變數對應到一個物件，單一職責配置
public record ASPNETCORE_ENVIRONMENT : EnvironmentVariableBase;

public record SYS_DATABASE_CONNECTION_STRING : EnvironmentVariableBase;

#if USE_REDIS
public record SYS_REDIS_URL : EnvironmentVariableBase;

#endif
public record DEFAULT_CACHE_EXPIRATION : EnvironmentVariableBase;

public record EXTERNAL_API : EnvironmentVariableBase;