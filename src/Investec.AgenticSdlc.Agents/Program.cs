using Investec.AgenticSdlc.Agents;

var agent = FoundryAgentFactory.CreateAgent();
var prompt = args.Length > 0
    ? string.Join(" ", args)
    : "Say hello in one sentence.";
var response = await agent.RunAsync(prompt);

Console.WriteLine(response);
