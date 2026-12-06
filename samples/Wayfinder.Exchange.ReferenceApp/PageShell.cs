using Wayfinder.Rendering.GovUk;

namespace Wayfinder.Exchange.ReferenceApp;

/// <summary>The GOV.UK page template every page uses, with the scripts Wayfinder's components need.</summary>
internal static class PageShell
{
    public static string Render(string title, string bodyHtml) => $$"""
        <!DOCTYPE html>
        <html lang="en" class="govuk-template">
        <head>
          <meta charset="utf-8">
          <title>{{GovUk.Esc(title)}} - Wayfinder Exchange reference app</title>
          <meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
          <link rel="stylesheet" href="/_content/Wayfinder.Rendering.GovUk/govuk-frontend/govuk-frontend.min.css">
          <link rel="stylesheet" href="/_content/Wayfinder.Rendering.GovUk/css/wayfinder-components.css">
        </head>
        <body class="govuk-template__body">
          <script>document.body.className += ' js-enabled' + ('noModule' in HTMLScriptElement.prototype ? ' govuk-frontend-supported' : '');</script>
          <a href="#main-content" class="govuk-skip-link" data-module="govuk-skip-link">Skip to main content</a>
          <header class="govuk-template__header">
            <div class="govuk-generic-header">
              <div class="govuk-generic-header__container govuk-width-container">
                <div class="govuk-generic-header__logo">
                  <a href="/" class="govuk-generic-header__homepage-link">Wayfinder Exchange</a>
                </div>
              </div>
            </div>
          </header>
          <div class="govuk-width-container">
            <main class="govuk-main-wrapper" id="main-content">
              {{bodyHtml}}
            </main>
          </div>
          <footer class="govuk-template__footer">
            <div class="govuk-footer">
              <div class="govuk-width-container">
                <div class="govuk-footer__meta">
                  <div class="govuk-footer__meta-item govuk-footer__meta-item--grow">
                    <div class="govuk-footer__meta-custom">
                      A local, in-memory reference host, signed in as a data officer. Nothing is kept when it stops.
                      <a class="govuk-footer__link" href="https://github.com/jonnymuir/Wayfinder.Exchange">github.com/jonnymuir/Wayfinder.Exchange</a>, MIT licensed.
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </footer>
          <script type="module" src="/_content/Wayfinder.Rendering.GovUk/js/wayfinder-govuk-frontend-init.js"></script>
          <script src="/_content/Wayfinder.Rendering.GovUk/js/wayfinder-waiting.js"></script>
          <script src="/_content/Wayfinder.Rendering.GovUk/js/wayfinder-poll.js"></script>
          <script type="module" src="/_content/Wayfinder.Rendering.GovUk/js/wayfinder-live-form.js"></script>
          <script src="/_content/Wayfinder.Rendering.GovUk/js/wayfinder-bulk-data-review.js"></script>
        </body>
        </html>
        """;
}
