using Orbita.Evals;

return await EvalApp.RunAsync(args, Environment.GetEnvironmentVariable, new HttpClient(), Console.Out);
