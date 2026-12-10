# Setting up feedback (for whoever publishes a build)

The app sends feedback and crash reports to a Google Form. Its answers go to a Google Sheet that only the form's owner can open. The app holds the form's address, never the sheet's.

1. Open <https://forms.new> and give the form a title, for example "PC Setup Helper feedback".
2. Add four questions. Choose **Paragraph** as the type for each, leave **Required** off, and name them:
   `type`, `message`, `contact`, `details`
3. In **Settings > Responses**: "Collect email addresses" = **Do not collect**; "Limit to 1 response" = **off**. In **Settings > Presentation**: "View results summary" = **off**.
4. Press **Publish**. Responders must be **Anyone with the link**.
5. **Responses > Link to Sheets > Create a new spreadsheet.** Leave the sheet's sharing on "Restricted".
6. Open the three-dot menu > **Pre-fill form** (or "Get pre-filled link"). Type each question's own name as its answer: `type` in type, `message` in message, `contact` in contact, `details` in details. Press **Get link**, then **Copy link**.
7. Save that link as the only line of a file named `feedback-form.txt` beside `build.bat`, and run `build.bat`.

8. For releases built on GitHub, store the same link as the repository secret `FEEDBACK_FORM` (Settings > Secrets and variables > Actions).

`feedback-form.txt` is in `.gitignore`: never commit it. Anyone who takes the app apart can find the form's address and send junk to it, but cannot read the answers. If that happens, stop accepting responses, make a new form and publish a new build.
