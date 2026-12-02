using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.ContentPublishing;
using Umbraco.Cms.Core.PropertyEditors;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Core.Strings;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.OperationStatus;

namespace Varmelast.Umbraco.EventHandlers;

// The shared primitives behind SiteStructureBootstrapper's Ensure* family: content types,
// data types, templates, properties, tabs and the named content nodes they create. One copy of
// one rule, so a heal cannot be fixed in one call site and missed in another.
//
// Ported from umbraco-template's shared library. Only what this repo's call sites actually use
// is kept - the original's other callers (its "shop"/"ai"/"booking" bootstrappers) are not in
// this repo, so their optional parameters, their create hooks and their two unused helpers were
// cut here rather than carried. If a parameter or a helper is needed again, add it back with its
// caller.
public static class ContentTypeEnsure
{
    public static async Task<IContentType?> CreateContentTypeAsync(IContentTypeService contentTypeService, ILogger logger, ContentType contentType, Guid userKey)
    {
        Attempt<ContentTypeOperationStatus> createAttempt = await contentTypeService.CreateAsync(contentType, userKey);
        if (!createAttempt.Success)
        {
            // A web-farm peer can create the same alias between the caller's Get() and this
            // CreateAsync - the duplicate-alias failure is then expected, and the peer's type is
            // the one to adopt. Without this re-fetch the whole bootstrap aborts for this
            // instance (the caller returns null and skips preset seeding) until the next boot.
            IContentType? winner = contentTypeService.Get(contentType.Alias);
            if (winner is not null)
            {
                return winner;
            }

            logger.LogWarning("Failed to create {Alias} content type: {Status}", contentType.Alias, createAttempt.Result);
            return null;
        }

        return contentTypeService.Get(contentType.Alias) ?? contentType;
    }

    // Resolves a data type by NAME first (the name this code would seed it with - so a data type
    // created by an earlier boot, or by hand under the same name, is reused rather than
    // duplicated), then by editor alias (the shipped built-in), and only creates when neither
    // finds one. Shared by every bootstrapper's property setup.
    public static async Task<IDataType?> ResolveDataTypeAsync(IDataTypeService dataTypeService, PropertyEditorCollection propertyEditors, IConfigurationEditorJsonSerializer configurationEditorJsonSerializer, string name, string editorAlias)
    {
        IDataType? byName = await dataTypeService.GetAsync(name);
        if (byName is not null)
        {
            return byName;
        }

        IEnumerable<IDataType> byEditor = await dataTypeService.GetByEditorAliasAsync(editorAlias);
        IDataType? existing = byEditor.FirstOrDefault();
        if (existing is not null)
        {
            return existing;
        }

        if (!propertyEditors.TryGet(editorAlias, out IDataEditor? editor) || editor is null)
        {
            return null;
        }

        var editorUiAlias = "Umb.PropertyEditorUi." + editorAlias.Replace("Umbraco.", string.Empty);
        var dataType = new DataType(editor, configurationEditorJsonSerializer, -1) { Name = name, EditorUiAlias = editorUiAlias };
        Attempt<IDataType, DataTypeOperationStatus> createAttempt = await dataTypeService.CreateAsync(dataType, Constants.Security.SuperUserKey);

        return createAttempt.Success ? createAttempt.Result : null;
    }

    public static async Task EnsureChildTypeAllowedAsync(IContentTypeService contentTypeService, ILogger logger, IContentType parentType, string childAlias, Guid userKey)
    {
        var allowed = parentType.AllowedContentTypes?.ToList() ?? new List<ContentTypeSort>();
        if (allowed.Any(c => c.Alias.Equals(childAlias, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        IContentType? childType = contentTypeService.Get(childAlias);
        if (childType is null)
        {
            return;
        }

        // Save a freshly loaded copy, never the caller's: an earlier EnsureTemplateAsync writes
        // AllowedTemplates through its own fresh instance, so saving the caller's older object
        // here wipes the template it just allowed (a fresh Shoes-only install ended up with
        // "this template is no longer allowed on this document type" on the home node). The
        // caller's object is then caught up, so a later save of it does not undo this either.
        IContentType fresh = contentTypeService.Get(parentType.Alias) ?? parentType;
        allowed = fresh.AllowedContentTypes?.ToList() ?? new List<ContentTypeSort>();
        if (allowed.Any(c => c.Alias.Equals(childAlias, StringComparison.OrdinalIgnoreCase)))
        {
            parentType.AllowedContentTypes = allowed;
            return;
        }

        allowed.Add(new ContentTypeSort(childType.Key, allowed.Count, childAlias));
        fresh.AllowedContentTypes = allowed;

        Attempt<ContentTypeOperationStatus> updateAttempt = await contentTypeService.UpdateAsync(fresh, userKey);
        if (!updateAttempt.Success)
        {
            logger.LogWarning("Failed to allow {ChildAlias} under {ParentAlias}: {Status}", childAlias, parentType.Alias, updateAttempt.Result);
            return;
        }

        parentType.AllowedContentTypes = allowed;
        parentType.AllowedTemplates = fresh.AllowedTemplates;
        if (fresh.DefaultTemplate is not null)
        {
            parentType.SetDefaultTemplate(fresh.DefaultTemplate);
        }
    }

    // Creates the view template if missing, then (re-)ensures it's in the content type's
    // AllowedTemplates. The re-fetch before UpdateAsync is load-bearing: CreateTemplateAsync
    // writes AllowedTemplates/DefaultTemplate straight to the database without updating the
    // in-memory object, so saving the stale one back wipes what it just set (observed on first
    // boot against an empty DB - see PR #113).
    public static async Task<int?> EnsureTemplateAsync(IContentTypeService contentTypeService, ITemplateService templateService, ILogger logger, IContentType contentType, string templateName, string templateAlias, Guid userKey, bool healTemplateName = false)
    {
        ITemplate? template = await templateService.GetAsync(templateAlias);
        if (template is null)
        {
            Attempt<Guid?, ContentTypeOperationStatus> createAttempt =
                await contentTypeService.CreateTemplateAsync(contentType.Key, templateName, templateAlias, false, userKey);
            if (!createAttempt.Success || createAttempt.Result is null)
            {
                logger.LogWarning("Failed to create template {Alias}: {Status}", templateAlias, createAttempt.Status);
                return null;
            }

            template = await templateService.GetAsync(createAttempt.Result.Value);
        }

        if (template is null)
        {
            return null;
        }

        // Heal (opt-in - the shop bootstrapper's copy did this, the others never asked for it):
        // a template's display Name can drift from what this bootstrapper now wants (e.g.
        // "Home (Gallery)" renamed to "Content Page (Gallery)" once the old separate
        // contentPage-per-theme templates were folded into this one). The Alias (and so the
        // physical .cshtml file it resolves to) never changes here, only the friendly Name.
        if (healTemplateName && template.Name != templateName)
        {
            template.Name = templateName;
            Attempt<ITemplate, TemplateOperationStatus> renameAttempt = await templateService.UpdateAsync(template, userKey);
            if (!renameAttempt.Success)
            {
                logger.LogWarning("Failed to rename template {Alias} to '{Name}': {Status}", templateAlias, templateName, renameAttempt.Status);
            }
        }

        IContentType fresh = contentTypeService.Get(contentType.Alias) ?? contentType;
        bool alreadyAllowed = fresh.AllowedTemplates?.Any(t => t.Id == template.Id) ?? false;
        if (!alreadyAllowed)
        {
            var allowedTemplates = fresh.AllowedTemplates?.ToList() ?? new List<ITemplate>();
            allowedTemplates.Add(template);
            fresh.AllowedTemplates = allowedTemplates;

            Attempt<ContentTypeOperationStatus> updateAttempt = await contentTypeService.UpdateAsync(fresh, userKey);
            if (!updateAttempt.Success)
            {
                logger.LogWarning("Failed to allow template {Alias} on {ContentTypeAlias}: {Status}", templateAlias, fresh.Alias, updateAttempt.Result);
            }
        }

        // Catch the caller's object up with the saved copy: callers keep using (and later saving)
        // the object they passed in, and saving its older AllowedTemplates would drop this one.
        contentType.AllowedTemplates = fresh.AllowedTemplates;

        return template.Id;
    }

    public static async Task<IContent> EnsureNamedChildAsync(IContentService contentService, IContentPublishingService contentPublishingService, ILogger logger, List<IContent> siblings, IContent parent, string alias, string name, int? templateId)
    {
        IContent? existing = siblings.FirstOrDefault(c => c.Name == name);
        if (existing is not null)
        {
            await PublishIfNeededAsync(existing, contentPublishingService, logger);
            return existing;
        }

        IContent node = contentService.Create(name, parent, alias);
        if (templateId.HasValue)
        {
            node.TemplateId = templateId;
        }

        contentService.Save(node);
        await PublishIfNeededAsync(node, contentPublishingService, logger);
        return node;
    }

    public static async Task PublishIfNeededAsync(IContent node, IContentPublishingService contentPublishingService, ILogger logger)
    {
        if (node.Published)
        {
            return;
        }

        await PublishAsync(node, contentPublishingService, logger);
    }

    public static async Task PublishAsync(IContent node, IContentPublishingService contentPublishingService, ILogger logger)
    {
        // An empty culture list publishes zero cultures - a harmless-looking no-op that still
        // reports Success. "*" is Constants.System.InvariantCulture, i.e. "publish the
        // invariant/default content" for a non-multilingual site like this one.
        var cultures = new List<CulturePublishScheduleModel> { new() { Culture = Constants.System.InvariantCulture } };
        Attempt<ContentPublishingResult, ContentPublishingOperationStatus> publishAttempt =
            await contentPublishingService.PublishAsync(node.Key, cultures, Constants.Security.SuperUserKey);
        if (!publishAttempt.Success)
        {
            logger.LogWarning("Failed to publish {Name}: {Status}", node.Name, publishAttempt.Status);
        }
    }

    // Value list / dropdown data type. Name-first ordering: an already-created data type under
    // this name is returned without requiring the editor to resolve at all, so an unresolvable
    // editor does not fail the whole call while the existing data type sits right there.
    public static async Task<IDataType?> EnsureValueListDataTypeAsync(IDataTypeService dataTypeService, PropertyEditorCollection propertyEditors, IConfigurationEditorJsonSerializer configurationEditorJsonSerializer, ILogger logger, string name, string editorAlias, IEnumerable<string> items, bool multiple, Guid userKey)
    {
        IDataType? existing = await dataTypeService.GetAsync(name);
        if (existing is not null && string.Equals(existing.EditorAlias, editorAlias, StringComparison.Ordinal))
        {
            return existing;
        }

        IEnumerable<IDataType> byEditor = await dataTypeService.GetByEditorAliasAsync(editorAlias);
        IDataType? template = byEditor.FirstOrDefault();
        if (template is null || !propertyEditors.TryGet(editorAlias, out IDataEditor? editor) || editor is null)
        {
            if (existing is not null)
            {
                return existing;
            }

            logger.LogWarning("Could not resolve the {EditorAlias} property editor - skipping {Name} data type.", editorAlias, name);
            return null;
        }

        object configuration = editorAlias == "Umbraco.DropDown.Flexible"
            ? new DropDownFlexibleConfiguration { Items = items.ToList(), Multiple = multiple }
            : new ValueListConfiguration { Items = items.ToList() };
        IConfigurationEditor configurationEditor = editor.GetConfigurationEditor();
        IDictionary<string, object> configurationData = configurationEditor.FromConfigurationObject(configuration, configurationEditorJsonSerializer);

        if (existing is not null)
        {
            // US-19 heal: "Shipping Countries" was originally created on Umbraco.DropDown.Flexible
            // before the Ctrl/Cmd-click UX problem was found - migrate an already-created data type
            // onto the correct editor rather than leaving every earlier install stuck on it forever.
            if (!string.Equals(existing.EditorAlias, editorAlias, StringComparison.Ordinal))
            {
                existing.Editor = editor;
                existing.EditorUiAlias = template.EditorUiAlias;
                existing.ConfigurationData = configurationData;

                Attempt<IDataType, DataTypeOperationStatus> healAttempt = await dataTypeService.UpdateAsync(existing, userKey);
                if (!healAttempt.Success)
                {
                    logger.LogWarning("Failed to migrate {Name} data type to {EditorAlias}: {Status}", name, editorAlias, healAttempt.Status);
                }
                return healAttempt.Success ? healAttempt.Result : existing;
            }

            return existing;
        }

        var dataType = new DataType(editor, configurationEditorJsonSerializer, -1)
        {
            Name = name,
            EditorUiAlias = template.EditorUiAlias,
            ConfigurationData = configurationData,
        };

        Attempt<IDataType, DataTypeOperationStatus> createAttempt = await dataTypeService.CreateAsync(dataType, userKey);
        return createAttempt.Success ? createAttempt.Result : null;
    }

    // Block List data type over a fixed set of element types - the three copies (ai, booking,
    // shop) were byte-identical.
    public static async Task<IDataType?> EnsureBlockListDataTypeAsync(IDataTypeService dataTypeService, PropertyEditorCollection propertyEditors, IConfigurationEditorJsonSerializer configurationEditorJsonSerializer, ILogger logger, string name, Guid userKey, params Guid[] contentElementTypeKeys)
    {
        IDataType? existing = await dataTypeService.GetAsync(name);
        if (existing is not null)
        {
            return existing;
        }

        if (!propertyEditors.TryGet("Umbraco.BlockList", out IDataEditor? editor) || editor is null)
        {
            logger.LogWarning("Could not resolve the Umbraco.BlockList property editor - skipping {Name} data type.", name);
            return null;
        }

        var configuration = new BlockListConfiguration
        {
            Blocks = contentElementTypeKeys.Select(key => new BlockListConfiguration.BlockConfiguration { ContentElementTypeKey = key }).ToArray(),
        };
        IConfigurationEditor configurationEditor = editor.GetConfigurationEditor();
        IDictionary<string, object> configurationData = configurationEditor.FromConfigurationObject(configuration, configurationEditorJsonSerializer);

        IEnumerable<IDataType> byEditor = await dataTypeService.GetByEditorAliasAsync("Umbraco.BlockList");
        var editorUiAlias = byEditor.FirstOrDefault()?.EditorUiAlias ?? "Umb.PropertyEditorUi.BlockList";

        var dataType = new DataType(editor, configurationEditorJsonSerializer, -1)
        {
            Name = name,
            EditorUiAlias = editorUiAlias,
            ConfigurationData = configurationData,
        };

        Attempt<IDataType, DataTypeOperationStatus> createAttempt = await dataTypeService.CreateAsync(dataType, userKey);
        return createAttempt.Success ? createAttempt.Result : null;
    }

    // The Meta Data tab (metaTitle/metaKeywords/metaDescription/metaRobots) every routable page
    // type carries. The booking/shop copies were equivalent; salon's differed only in omitting
    // Type = PropertyGroupType.Group on the nested group (rendered as a differently-nested tab
    // in the backoffice), skipping the log when the text data types didn't resolve, and not
    // checking the "meta" tab's Type - merged on booking/shop's (more correct) shape. Existing
    // installs are untouched either way: the idempotency check is by metaTitle property alias,
    // so the tab is never re-created for a type that already has one.
    public static async Task EnsureMetaDataTabAsync(IContentTypeService contentTypeService, IDataTypeService dataTypeService, PropertyEditorCollection propertyEditors, IConfigurationEditorJsonSerializer configurationEditorJsonSerializer, IShortStringHelper shortStringHelper, ILogger logger, IContentType contentType, IEnumerable<string> metaRobotsOptions, Guid userKey)
    {
        if (contentType.PropertyTypes.Any(p => p.Alias == "metaTitle"))
        {
            return;
        }

        IDataType? textstring = await ResolveDataTypeAsync(dataTypeService, propertyEditors, configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ResolveDataTypeAsync(dataTypeService, propertyEditors, configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? metaRobots = await EnsureValueListDataTypeAsync(dataTypeService, propertyEditors, configurationEditorJsonSerializer, logger, "Meta Robots", "Umbraco.DropDown.Flexible", metaRobotsOptions, multiple: false, userKey);
        if (textstring is null || textarea is null)
        {
            logger.LogWarning("Could not resolve Textstring/Textarea data types - skipping Meta Data tab for {ContentTypeAlias}.", contentType.Alias);
            return;
        }

        var groups = contentType.PropertyGroups.ToList();
        if (!groups.Any(g => g.Alias == "meta" && g.Type == PropertyGroupType.Tab))
        {
            groups.Add(new PropertyGroup(isPublishing: false) { Name = "Meta", Alias = "meta", Type = PropertyGroupType.Tab });
        }

        // A Group nested inside a Tab has no dedicated parent field on this model - Umbraco
        // encodes the nesting as the compound alias "{tabAlias}/{groupAlias}".
        var metaDataGroup = new PropertyGroup(isPublishing: false) { Name = "Meta Data", Alias = "meta/metaData", Type = PropertyGroupType.Group };
        metaDataGroup.PropertyTypes!.Add(new PropertyType(shortStringHelper, textstring, "metaTitle") { Name = "Meta Title" });
        metaDataGroup.PropertyTypes!.Add(new PropertyType(shortStringHelper, textstring, "metaKeywords") { Name = "Meta Keywords" });
        metaDataGroup.PropertyTypes!.Add(new PropertyType(shortStringHelper, textarea, "metaDescription") { Name = "Meta Description" });
        if (metaRobots is not null)
        {
            metaDataGroup.PropertyTypes!.Add(new PropertyType(shortStringHelper, metaRobots, "metaRobots") { Name = "Meta Robots" });
        }
        groups.Add(metaDataGroup);
        // Assigning a whole new collection back through the setter, rather than mutating
        // contentType.PropertyGroups in place - the in-place Add silently fails to persist when
        // the type started with no groups, and surfaces later as "No PropertyType exists with
        // the supplied alias" at runtime.
        contentType.PropertyGroups = new PropertyGroupCollection(groups);

        Attempt<ContentTypeOperationStatus> metaUpdateAttempt = await contentTypeService.UpdateAsync(contentType, userKey);
        if (!metaUpdateAttempt.Success)
        {
            logger.LogWarning("Failed to add Meta Data tab to {ContentTypeAlias}: {Status}", contentType.Alias, metaUpdateAttempt.Result);
        }
    }

    // Adds (or heals) a single property on a content type. The shop copy carried the two heal
    // paths and the booking copy carried group auto-creation - merged with the booking behavior
    // behind createGroupIfMissing (the shop's groups always pre-exist and its copy would warn
    // instead, so the shop keeps false and a mistyped group alias stays a visible warning
    // instead of silently scattering properties into a brand-new group).
    //
    // Alias drift is healed by renaming the existing PropertyType in place, never by adding the
    // new alias and dropping the old one: Umbraco stores property *values* against the property
    // type's own id rather than its alias, so a rename carries every existing node's value
    // across with it, while add-then-remove would silently throw them all away. Returns either
    // way - on success the property now exists under the new alias (nothing left to do), and on
    // failure adding it as a second, empty property would be worse than retrying next boot.
    public static async Task EnsureContentTypePropertyAsync(IContentTypeService contentTypeService, IShortStringHelper shortStringHelper, ILogger logger, IContentType contentType, string groupAlias, string alias, string name, IDataType? dataType, Guid userKey, string? groupName = null, bool createGroupIfMissing = false)
    {
        if (contentType.PropertyTypes.Any(p => p.Alias == alias))
        {
            // Already there. Nothing is rewritten: a property an editor has relabelled or
            // retyped keeps their choice.
            return;
        }

        PropertyGroup? group = contentType.PropertyGroups.FirstOrDefault(g => g.Alias == groupAlias);
        if (group is null)
        {
            if (!createGroupIfMissing)
            {
                logger.LogWarning("Could not add {Alias} property to {ContentTypeAlias} - missing data type or property group.", alias, contentType.Alias);
                return;
            }

            group = new PropertyGroup(isPublishing: false) { Name = groupName ?? groupAlias, Alias = groupAlias };
            var groups = contentType.PropertyGroups.ToList();
            groups.Add(group);
            contentType.PropertyGroups = new PropertyGroupCollection(groups);
        }

        if (dataType is null)
        {
            logger.LogWarning("Could not add {Alias} property to {ContentTypeAlias} - missing data type or property group.", alias, contentType.Alias);
            return;
        }

        group.PropertyTypes!.Add(new PropertyType(shortStringHelper, dataType, alias) { Name = name });

        Attempt<ContentTypeOperationStatus> updateAttempt = await contentTypeService.UpdateAsync(contentType, userKey);
        if (!updateAttempt.Success)
        {
            logger.LogWarning("Failed to add {Alias} property to {ContentTypeAlias}: {Status}", alias, contentType.Alias, updateAttempt.Result);
        }
    }
}
