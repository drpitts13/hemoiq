# Lab setup wizard

The first time HemoIQ opens a database that has no laboratory profile (the default laboratory name and no report header) and no setup on record, it offers the **Lab Setup Wizard**. **Tools → Lab Setup Wizard** opens it at any time.

The wizard has five steps. **Next** keeps a step's entries, **Skip this step** leaves those settings as they are, and **Back** returns to an earlier step. Nothing is saved until **Finish**.

1. **Laboratory and report header**: laboratory name, department, and the address, phone and accreditation printed on reports. The report template in Preferences adds a logo and a footer.
2. **Users and roles**: until the first user is registered, anyone can record results. When no user exists, enter your Windows login and initials to become the first Administrator. **Manage users** opens the Users dialog to add other users and roles.
3. **ACS antigens**: antigens added to the fixed core. An antibody to each one must also be ruled out before *All clinically significant antibodies ruled out* is suggested. Names are case-sensitive.
4. **Backups**: the backup folder (use another disk or a network share), how often to back up (0 = off) and how many backups to keep.
5. **Theme**: System, Light, Dark or High contrast, for this workstation.

**Finish** needs the *Configure preferences* permission. It saves the steps that were not skipped and writes one *lab_setup* entry in the audit log, with the values before and after. **Skip setup** changes nothing but records that setup was declined, so it is not offered again at start-up. Closing the window with its close button records nothing, so the wizard is offered again next time.

Every setting can also be changed later in **Tools → Preferences**.
