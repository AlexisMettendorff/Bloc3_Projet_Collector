using Collector.Web;

// Front de démonstration de Collector.shop : pages statiques (wwwroot) qui appellent les API par le même Ingress
// et se connectent à Keycloak en Authorization Code + PKCE (docs/05). Le serveur ne détient aucun jeton.
var builder = WebApplication.CreateBuilder(args);
builder.AddFront();

var app = builder.Build();
app.UseFront();
app.Run();

/// <summary>Point d'entrée exposé aux tests d'intégration (WebApplicationFactory).</summary>
public partial class Program;
