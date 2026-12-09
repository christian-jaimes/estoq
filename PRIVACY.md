# estoq privacy policy

Last updated: 5 December 2026

estoq is an open source point of sale and inventory app for Windows. It works offline and has no estoq server. This policy explains what happens to your data, including when you choose to connect Google Drive for backups.

## What estoq stores

Your store data (products, sales, staff, settings) is kept in an encrypted database on your own computer, in `%ProgramData%\estoq`. We (the estoq project) never receive it, and we run no servers that could receive it.

## Google Drive backup (optional)

Backups to Google Drive are off until you click **Connect Google Drive** in Settings > Data and approve the request on Google's sign-in page.

- **What estoq asks Google for:**
  - Access to its own hidden app data folder in your Drive (`drive.appdata`). estoq cannot see, read or change any of your other Drive files, and other apps cannot see this folder.
  - Only if you turn on **Create a catalog** in Settings > Data: access to the files and folders estoq itself creates in your Drive (`drive.file`), so it can keep a product catalog folder you can share. estoq still cannot see or change any other file in your Drive. The catalog holds product pictures, names, brands, types, descriptions, sale prices and variants, never costs, margins or stock. Nothing is shared unless you share the folder yourself.
  - Your email address (`openid email`), only to show which account is connected.
- **What is uploaded:** encrypted backup files of your estoq database. They are encrypted on your computer before upload with a key derived from your recovery key. Google and the estoq project cannot read them. Without your recovery key (or the key kept on your computer), a backup cannot be opened.
- **Where it goes:** straight from your computer to Google Drive. Nothing passes through any estoq server.
- **Where the sign-in token is kept:** on your computer, protected by Windows. It is never sent anywhere except to Google.
- **Storage:** backups use your own Google storage quota.
- **Disconnecting:** use Settings > Data > Disconnect in estoq, which removes the token from your computer. You can also remove estoq's access at https://myaccount.google.com/permissions, and delete its backups from your Drive's app data in Google Drive settings (Manage apps).

estoq's use of information received from Google APIs follows the [Google API Services User Data Policy](https://developers.google.com/terms/api-services-user-data-policy), including the Limited Use requirements. In short: the data is used only to provide the backup and restore feature you asked for; it is not used for advertising, sold, shared with third parties or read by people.

## Other network use

estoq can fetch public currency exchange rates from the internet when you ask it to. These requests contain no store or customer data. Apart from that and the optional Drive backup, estoq makes no network connections and has no analytics or tracking.

## Your customers' data

estoq stores what you enter (for example sales and staff names) in your own database. You are responsible for how you use it and for the laws that apply to your business.

## Changes

If this policy changes, the new version is published in the estoq repository with a new date.

## Contact

Questions: open an issue at https://github.com/christian-jaimes/estoq/issues
