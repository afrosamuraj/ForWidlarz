using X.Models;
using X.Database;
using Microsoft.EntityFrameworkCore;
using System.Data;
using X.Models.DB;
using X.Models.DB.FireBird;

namespace X.Services
{
    public class DostawaService : IDostawaService
    {
        private readonly HttpContext _httpContext;
        private readonly DatabaseContext _dbContext;

        private readonly IAddPzToRaksService _raksService;
        private readonly IFirebirdDataService _fireBirdDataService;
        private readonly IUniqueService _uniqueService;

        private readonly UserRole currentUserRole;
        private readonly int currentUserId;

        public DostawaService(IHttpContextAccessor httpContext, DatabaseContext dbContext, IAddPzToRaksService raksService,
            IFirebirdDataService firebirdDataService, IUniqueService uniqueService)
        {
            _httpContext = httpContext.HttpContext!;
            _dbContext = dbContext;

            _raksService = raksService;
            _fireBirdDataService = firebirdDataService;
            _uniqueService = uniqueService;

            currentUserRole = (UserRole)Enum.Parse(typeof(UserRole), _httpContext.Request.Headers[AppConfig.UserRole].ToString());
            currentUserId = Convert.ToInt32(_httpContext.Request.Headers[AppConfig.UserId].ToString());
        }

        public async Task<string> SendDostawaToX(int dostawaId)
        {
            var dostawa = _dbContext.Dostawa.Include(x => x.DostawaDetails).Include(x => x.OwnedBy).Where(x => x.Id == dostawaId).FirstOrDefault();

            if (dostawa == null)
                throw new BadHttpRequestException("Nie ma takiej dostawy.");

            if (currentUserRole == UserRole.Magazynier && dostawa.CreatedById != currentUserId)
                throw new BadHttpRequestException("Brak uprawnień.");

            if (currentUserRole == UserRole.Dostawca && dostawa.OwnedById != currentUserId)
                throw new BadHttpRequestException("Brak uprawnień.");

            if (!dostawa.DostawaDetails.Any())
                throw new BadHttpRequestException("Dostawa nie posiada żadnego towaru.");

            if (currentUserRole == UserRole.Dostawca && dostawa.SendToX)
                throw new BadHttpRequestException("Dostawa juz byla wysłana do X.");

            if (dostawa.ApprovedById != null)
                throw new BadHttpRequestException("Dostawa juz byla wysłana do RAKSa.");

            dostawa.SendToX = !dostawa.SendToX;
            dostawa.SendToXDate = dostawa.SendToX ? DateTime.Now : null;

            _dbContext.Dostawa.Update(dostawa);
            if (dostawa.SendToX)
            {
                await _dbContext.DostawaDetailsCopy.AddRangeAsync(dostawa.DostawaDetails.Select(x => x.DostawaDetailsDbToDostawaDetailsCopyDb()));
            }
            else
            {
                var listToRemove = await _dbContext.DostawaDetailsCopy.Where(x => x.DostawaId == dostawaId).Select(x => new DostawaDetailCopyDb { Id = x.Id }).ToListAsync();
                _dbContext.DostawaDetailsCopy.RemoveRange(listToRemove);
            }
            await _dbContext.SaveChangesAsync();

            return "Zrobione.";
        }

        private string? GenerateBarCode(int idOfDetail, DostawaDb dostawa)
        {
            var producentCode = dostawa?.OwnedBy?.ProducentCode;

            if (String.IsNullOrWhiteSpace(producentCode) || producentCode?.Length < 2 || producentCode?.Length > 3)
            {
                throw new BadHttpRequestException("Kod dostawcy musi byc dwu/trzy znakowy.");
            }
            if (producentCode?.Length == 2)
            {
                producentCode = $"0{producentCode}";
            }

            var timeCode = "";
            if (dostawa?.SendToX == false)
            {
                timeCode = DateTime.Now.ToString("ddMM");
            }
            else
            {
                timeCode = dostawa?.SendToXDate?.ToString("ddMM");
            }

            return $"{producentCode}{timeCode}{String.Join("", idOfDetail.ToString("000").TakeLast(3).ToList())}";
        }

        public async Task<string> ApproveDostawa(int dostawaId, bool skippAddPzToRaks = false)
        {
            if (currentUserRole == UserRole.Dostawca)
                throw new BadHttpRequestException("Brak uprawnień.");

            if (skippAddPzToRaks && currentUserRole != UserRole.Admin)
                throw new BadHttpRequestException("Brak uprawnień.");

            var dostawa = _dbContext.Dostawa.Include(x => x.OwnedBy).ThenInclude(x => x.DostawcaTowary).Where(x => x.Id == dostawaId).FirstOrDefault();

            if (dostawa == null)
                throw new BadHttpRequestException("Nie ma takiej dostawy.");

            if (!dostawa.SendToX)
                throw new BadHttpRequestException("Dostawa nie jest wysłana do X.");

            if (dostawa.ApprovedById != null)
                throw new BadHttpRequestException("Dostawa juz byla wysłana do RAKSa.");

            if (dostawa.OwnedBy.MagazynNumberRaks == null)
                throw new BadHttpRequestException("Błędny numer magazynu dostawcy.");

            if (dostawa.OwnedBy.IdDostawcaRaks == null)
                throw new BadHttpRequestException("Błędny numer magazynu dostawcy.");

            dostawa.ApprovedById = currentUserId;

            var dostawaDetails = await _dbContext.DostawaDetail.Where(x => x.DostawaId == dostawaId).ToListAsync();

            if (!dostawaDetails.Any())
                throw new BadHttpRequestException("Dostawa nie posiada żadnego towaru.");

            if (dostawaDetails.Any(x => x.Price == null))
                throw new BadHttpRequestException("W detalach dostawy brakuje ceny.");

            if (dostawa.OwnedBy.Vat_WartoscStawkiRaks == null && dostawaDetails.Any(x => x.Vat_IdStawki == null || x.Vat_WartoscStawki == null))
                throw new BadHttpRequestException("W detalach dostawy brakuje ustawionego Vat-u.");

            if (dostawa.OwnedBy.Vat_WartoscStawkiRaks != null && dostawaDetails.Any(x => x.Vat_IdStawki != null || x.Vat_WartoscStawki != null))
                throw new BadHttpRequestException("Vat jest ustawiony dla Dostawcy, więc detale dostawy nie mogą mieć ustawionego Vat-u.");

            var currentUserRaksName = await _dbContext.Users.AsNoTracking().Where(x => x.Id == currentUserId).Select(x => x.UserNameRaks).FirstAsync();

            if (currentUserRaksName == null || currentUserRaksName == "-")
                throw new BadHttpRequestException("Użytkownik nie ma ustawionej swojej nazwy z Raksa.");

            if (skippAddPzToRaks && currentUserRole == UserRole.Admin)
            {
                var a = DateTime.Now.Date.AddDays(-(DateTime.Now.Day - 1));
                var b = DateTime.Now.Date.AddMonths(1).AddDays(-(DateTime.Now.Day - 1)).AddSeconds(-1);
                var maxNumber = _dbContext.Dostawa
                    .Where(x =>
                        x.CreatedDate >= a &&
                        x.CreatedDate <= b &&
                        EF.Functions.Like(x.NumberPz!, "__/__/__/9___"))
                    .OrderByDescending(x => x.CreatedDate)
                    .Select(x => x.NumberPz)
                    .FirstOrDefault();

                if (maxNumber == null)
                {
                    dostawa.NumberPz = $"{DateTime.Now:yy}/{DateTime.Now:MM}/{dostawa.OwnedBy.MagazynNumberRaks}/9000";
                }
                else
                {
                    dostawa.NumberPz = $"{DateTime.Now:yy}/{DateTime.Now:MM}/{dostawa.OwnedBy.MagazynNumberRaks}/{Convert.ToInt32(maxNumber.Split('/').Last()) + 1}";
                }
            }
            else
            {
                dostawa.NumberPz = await _raksService.SavePzAndRelatedInRaks(dostawa, dostawaDetails, currentUserRaksName);
            }

            dostawa.ApprovedDate = DateTime.Now;

            foreach (var detail in dostawaDetails)
            {
                _dbContext.Magazyn.Add(new MagazynDb
                {
                    Quantity = detail.Quantity,
                    DostawaDetailId = detail.Id
                });
            }

            _dbContext.Dostawa.Update(dostawa);
            _dbContext.DostawaDetail.UpdateRange(dostawaDetails);
            await _dbContext.SaveChangesAsync();

            return "Zrobione.";
        }
        
        public async Task<DostawaResponse> GetAllDostawy(DostawaRequest data)
        {
            var queryCount = _dbContext.Dostawa.AsNoTracking();
            var query = _dbContext.Dostawa.AsNoTracking().Include(x => x.OwnedBy).Include(x => x.ApprovedBy).Include(x => x.CreatedBy).AsQueryable();

            if (currentUserRole == UserRole.Dostawca)
            {
                queryCount = queryCount.Where(x => x.OwnedById == currentUserId);
                query = query.Where(x => x.OwnedById == currentUserId);
            }
            else if (data.SearchByOwnerId != default)
            {
                queryCount = queryCount.Where(x => x.OwnedById == data.SearchByOwnerId);
                query = query.Where(x => x.OwnedById == data.SearchByOwnerId);
            }
            
            if (currentUserRole == UserRole.Magazynier)
            {
                queryCount = queryCount.Where(x => x.SendToX || x.CreatedById == currentUserId);
                query = query.Where(x => x.SendToX || x.CreatedById == currentUserId);
            }

            int count = await queryCount.CountAsync();
            List<Dostawa> response = await query
                .OrderByDescending(x => x.Id)
                .Select(x => x.DostawaDbToDostawa())
                .Skip(data.PageNumber * data.ItemsOnPage)
                .Take(data.ItemsOnPage)
                .ToListAsync();

            return new DostawaResponse { Total = count, Results = response };
        }

        public async Task<string> CreateDostawa(int? ownerId)
        {
            if ((currentUserRole == UserRole.Admin || currentUserRole == UserRole.Magazynier) && ownerId == null)
            {
                throw new BadHttpRequestException("Proszę podać numer dostawcy.");
            }

            await _uniqueService.InsertDostawa(_dbContext, new DostawaDb()
            {
                CreatedById = currentUserId,
                CreatedDate = DateTime.Now,
                OwnedById = currentUserRole == UserRole.Admin || currentUserRole == UserRole.Magazynier ? (int)ownerId! : currentUserId
            });

            return "Dostawa stworzona.";
        }

        public async Task<string> RemoveDostawa(int dostawaId)
        {
            var dostawa = await _dbContext.Dostawa.AsNoTracking()
                .Include(x => x.DostawaDetails).ThenInclude(x => x.MagazynToWydanieDetail)
                .Include(x => x.OwnedBy).Where(x => x.Id == dostawaId).FirstOrDefaultAsync();

            if (dostawa == null)
                throw new BadHttpRequestException("Nie ma takiej dostawy.");

            if (currentUserRole == UserRole.Dostawca && dostawa.OwnedById != currentUserId)
                throw new BadHttpRequestException("Brak uprawnień.");

            if (currentUserRole == UserRole.Dostawca && dostawa.SendToX)
                throw new BadHttpRequestException("Brak możliwości edycji, dostawa wysłana do X.");

            if (currentUserRole == UserRole.Magazynier && dostawa.CreatedById != currentUserId)
                throw new BadHttpRequestException("Brak uprawnień.");

            if (currentUserRole != UserRole.Admin && dostawa.ApprovedById != null)
                throw new BadHttpRequestException("Brak możliwości edycji, dostawa wysłana do RAKSa.");

            if (dostawa.DostawaDetails.Any(x => x.MagazynToWydanieDetail.Any()))
            {
                throw new BadHttpRequestException("Nie można usunąć dostawy ponieważ towar został juz pobrany do wydania zewnętrznego. Proszę usunąć najpierw towar z wydania zewnętrznego.");
            }

            _dbContext.Dostawa.Remove(new DostawaDb() { Id = dostawaId });
            await _dbContext.SaveChangesAsync();

            return "Dostawa usunięta.";
        }

        public async Task<DostawaDetailsResponse> GetDostawaDetails(DostawaDetailsRequest data)
        {
            var queryCount = _dbContext.DostawaDetail.AsNoTracking().Where(x => x.DostawaId == data.DostawaId && x.PrzychodChildToDostawaDetailId == null);
            var queryAnyDetailWithVat = _dbContext.DostawaDetail.AsNoTracking()
                .Where(x => x.DostawaId == data.DostawaId && x.Vat_WartoscStawki != null && x.PrzychodChildToDostawaDetailId == null);
            var query = _dbContext.Dostawa.AsNoTracking()
                .Include(x => x.DostawaDetails.Where(x => x.PrzychodChildToDostawaDetailId == null).OrderBy(x => x.Id).Skip(data.PageNumber * data.ItemsOnPage).Take(data.ItemsOnPage))
                .Include(x => x.OwnedBy)
                .Where(x => x.Id == data.DostawaId);

            if (currentUserRole == UserRole.Dostawca)
            {
                queryCount = queryCount.Where(x => x.Dostawa.OwnedById == currentUserId);
                queryAnyDetailWithVat = queryAnyDetailWithVat.Where(x => x.Dostawa.OwnedById == currentUserId);
                query = query.Where(x => x.OwnedById == currentUserId);
            }

            int count = await queryCount.CountAsync();
            var dostawa = new DostawaDb();
            if (count != 0)
            {
                dostawa = await query.FirstOrDefaultAsync();
                if (dostawa == null)
                {
                    throw new BadHttpRequestException("Nie ma takiej dostawy.");
                }
            }
            else
            {
                var exisitngDostawa = await _dbContext.Dostawa.AsNoTracking().Include(x => x.OwnedBy).Where(x => x.Id == data.DostawaId).FirstOrDefaultAsync();
                if (exisitngDostawa == null)
                {
                    throw new BadHttpRequestException("Nie ma takiej dostawy.");
                }
                return new DostawaDetailsResponse {
                    Total = count,
                    Results = new List<DostawaDetailWithTowarDescription>(),
                    VatSetOnUser = exisitngDostawa.OwnedBy.Vat_WartoscStawkiRaks != null ? true : false,
                    AnyDetailWithVat = false };
            }

            bool anyDetailWithVat = await queryAnyDetailWithVat.AnyAsync();

            var towarNames = await _fireBirdDataService.GetTowaryByIds(dostawa.DostawaDetails.Select(x => x.TowarId).ToList(), true);

            var detailsListWithDescription = dostawa.DostawaDetails.Select(x => new DostawaDetailWithTowarDescription
            {
                Id = x.Id,
                AdditionalInfo = x.AdditionalInfo,
                Price = currentUserRole == UserRole.Dostawca ? null : x.Price,
                Quantity = x.Quantity,
                Vat_WartoscStawki = x.Vat_WartoscStawki?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                TowarName = towarNames.Where(y => y.Id == x.TowarId).Select(z => $"{z.NAZWA} ({z.JEDNOSTKA})").First().ToString(),
                Barcode = x.Barcode + (x.ApprovedWhileGgn ? "*" : String.Empty)
            }).ToList();

            return new DostawaDetailsResponse {
                Total = count,
                Results = detailsListWithDescription,
                VatSetOnUser = dostawa.OwnedBy.Vat_WartoscStawkiRaks != null ? true : false,
                AnyDetailWithVat = anyDetailWithVat
            };
        }

        private async Task<DostawaDb> ValidateDostawaAction(int dostawaId)
        {
            var dostawa = await _dbContext.Dostawa.Include(x => x.OwnedBy).ThenInclude(x => x.DostawcaTowary).AsNoTracking()
                .Where(x => x.Id == dostawaId).FirstOrDefaultAsync();

            if (dostawa == null)
                throw new BadHttpRequestException("Nie ma takiej dostawy.");

            if (currentUserRole == UserRole.Dostawca && dostawa.OwnedById != currentUserId)
                throw new BadHttpRequestException("Brak uprawnień.");

            if (currentUserRole == UserRole.Dostawca && dostawa.SendToX)
                throw new BadHttpRequestException("Brak możliwości edycji, dostawa wysłana do X.");

            return dostawa;
        }

        private void VatValidation(int? vat_IdStawki, int? vat_WartoscStawki, DostawaDb dostawa)
        {
            if (dostawa.OwnedBy.Vat_WartoscStawkiRaks == null && ((vat_IdStawki == null && vat_WartoscStawki != null) || (vat_IdStawki != null && vat_WartoscStawki == null)))
                throw new BadHttpRequestException("Wartość stawki Vat i Id stawki Vat musi byc ustawiona razem.");

            if (dostawa.OwnedBy.Vat_WartoscStawkiRaks != null && (vat_IdStawki != null || vat_WartoscStawki != null))
                throw new BadHttpRequestException("Vat jest już ustawiony dla Dostawcy, nie moze zostac ustawiony dla detalu.");
        }

        public async Task<string> CreateDostawaDetail(int towarId, int quantity, int dostawaId, int? vat_IdStawki, int? vat_WartoscStawki, decimal? price, string? additionalInfo)
        {
            var dostawa = await ValidateDostawaAction(dostawaId);

            if (currentUserRole == UserRole.Magazynier && dostawa.SendToX == false && dostawa.CreatedById != currentUserId)
                throw new BadHttpRequestException("Brak możliwości edycji, dostawa nie jest jeszcze wysłana do X.");

            await CheckEditionPosibility(dostawa);

            VatValidation(vat_IdStawki, vat_WartoscStawki, dostawa);

            if (price == null)
            {
                var towar = _dbContext.DostawcaTowar.Where(x => x.DostawcaId == dostawa.OwnedById && x.TowarId == towarId).FirstOrDefault();
                price = towar?.Price;
            }

            var detailToInsert = new DostawaDetailDb()
            {
                AdditionalInfo = additionalInfo,
                Price = price,
                Vat_IdStawki = vat_IdStawki,
                Vat_WartoscStawki = vat_WartoscStawki,
                TowarId = towarId,
                Quantity = quantity,
                DostawaId = dostawaId
            };

            var applyGgnForTowar = dostawa.OwnedBy.DostawcaTowary.Where(x => x.TowarId == detailToInsert.TowarId).FirstOrDefault();
            if (!String.IsNullOrWhiteSpace(dostawa.OwnedBy.Ggn) && dostawa.OwnedBy.GgnExpirationDate > DateTime.Now &&
                applyGgnForTowar != null && applyGgnForTowar.ApplyGgn)
            {
                detailToInsert.ApprovedWhileGgn = true;
            }

            _dbContext.DostawaDetail.Add(detailToInsert);
            await _dbContext.SaveChangesAsync();

            detailToInsert.Barcode = GenerateBarCode(detailToInsert.Id, dostawa);
            await _dbContext.SaveChangesAsync();

            if (dostawa.ApprovedById != null)
            {
                _dbContext.Magazyn.Add(new MagazynDb
                {
                    Quantity = detailToInsert.Quantity,
                    DostawaDetailId = detailToInsert.Id
                });

                await _dbContext.SaveChangesAsync();
            }

            return "Detal dostawy stworzony.";
        }

        public async Task<string> EditDostawaDetail(int id, int quantity, int dostawaId, int? vat_IdStawki, int? vat_WartoscStawki, decimal? price, string? additionalInfo)
        {
            var dostawa = await ValidateDostawaAction(dostawaId);

            if (currentUserRole == UserRole.Magazynier && dostawa.SendToX == false)
                throw new BadHttpRequestException("Brak możliwości edycji, dostawa nie wysłana do X.");

            await CheckEditionPosibility(dostawa);

            VatValidation(vat_IdStawki, vat_WartoscStawki, dostawa);

            var dostawaDetailToUpdate = new DostawaDetailDb()
            {
                Id = id,
                AdditionalInfo = additionalInfo,
                Price = price,
                Vat_IdStawki = vat_IdStawki,
                Vat_WartoscStawki = vat_WartoscStawki,
                Quantity = quantity
            };
            _dbContext.DostawaDetail.Update(dostawaDetailToUpdate);
            if (currentUserRole == UserRole.Dostawca)
            {
                _dbContext.Entry(dostawaDetailToUpdate).Property(x => x.Price).IsModified = false;
                _dbContext.Entry(dostawaDetailToUpdate).Property(x => x.Vat_IdStawki).IsModified = false;
                _dbContext.Entry(dostawaDetailToUpdate).Property(x => x.Vat_WartoscStawki).IsModified = false;
            }
            _dbContext.Entry(dostawaDetailToUpdate).Property(x => x.Barcode).IsModified = false;
            _dbContext.Entry(dostawaDetailToUpdate).Property(x => x.DostawaId).IsModified = false;
            _dbContext.Entry(dostawaDetailToUpdate).Property(x => x.TowarId).IsModified = false;
            _dbContext.Entry(dostawaDetailToUpdate).Property(x => x.ApprovedWhileGgn).IsModified = false;
            await _dbContext.SaveChangesAsync();

            if (dostawa.ApprovedById != null)
            {
                var magazynDetail = await _dbContext.Magazyn.Where(x => x.DostawaDetailId == id).FirstOrDefaultAsync();
                if (magazynDetail != null)
                {
                    magazynDetail.Quantity = quantity;
                    await _dbContext.SaveChangesAsync();
                }
            }

            return "Detal dostawy zaktualizowany.";
        }

        public async Task<string> RemoveDostawaDetail(int dostawaId, int dostawaDetailId)
        {
            var dostawa = await ValidateDostawaAction(dostawaId);

            if (currentUserRole == UserRole.Magazynier && dostawa.SendToX == false)
                throw new BadHttpRequestException("Brak możliwości edycji, dostawa nie wysłana do X.");
            
            await CheckEditionPosibility(dostawa);

            _dbContext.DostawaDetail.Remove(new DostawaDetailDb { Id = dostawaDetailId });
            await _dbContext.SaveChangesAsync();

            if (dostawa.ApprovedById != null)
            {
                var magazynDetail = await _dbContext.Magazyn.Where(x => x.DostawaDetailId == dostawaDetailId).FirstOrDefaultAsync();
                if (magazynDetail != null)
                {
                    _dbContext.Magazyn.Remove(magazynDetail);
                    await _dbContext.SaveChangesAsync();
                }
            }

            return "Detal dostawy usunięty.";
        }

        private async Task CheckEditionPosibility(DostawaDb dostawa)
        {
            if (dostawa.ApprovedById != null)
            {
                if (currentUserRole != UserRole.Admin)
                {
                    throw new BadHttpRequestException("Tylko admin może edytować po akceptacji w X.");
                }

                var details = await _dbContext.DostawaDetail.AsNoTracking()
                    .Include(x => x.RozwagaToDostawaDetail)
                    .Include(x => x.RozchodToDostawaDetail)
                    .Include(x => x.PrzychodToDostawaDetail)
                    .Include(x => x.MagazynToWydanieDetail)
                    .Where(x => x.DostawaId == dostawa.Id).ToListAsync();

                if (details.Any(x => x.RozwagaToDostawaDetail.Any()))
                {
                    throw new BadHttpRequestException("Nie można wykonać operacji ponieważ dla PZ istnieje rozwaga. Proszę usunąć najpierw rozwagę.");
                }
                if (details.Any(x => x.RozchodToDostawaDetail.Any()))
                {
                    throw new BadHttpRequestException("Nie można wykonać operacji ponieważ dla PZ istnieje rozchód wewnętrzny. Proszę usunąć najpierw rozchód wewnętrzny.");
                }
                if (details.Any(x => x.PrzychodToDostawaDetail.Any()))
                {
                    throw new BadHttpRequestException("Nie można wykonać operacji ponieważ dla PZ istnieje przychód wewnętrzny. Proszę usunąć najpierw przychód wewnętrzny.");
                }
                if (details.Any(x => x.MagazynToWydanieDetail.Any()))
                {
                    throw new BadHttpRequestException("Nie można wykonać operacji ponieważ towar z PZ został juz pobrany do wydania zewnętrznego. Proszę usunąć najpierw towar z wydania zewnętrznego.");
                }
            }
        }

        public async Task<DostawaDetailsResponse> GetDostawaDetailsComparison(DostawaDetailsRequest data)
        {
            if (!(currentUserRole == UserRole.Admin || currentUserRole == UserRole.Magazynier))
                throw new BadHttpRequestException("Brak uprawnień.");
            
            var query = await _dbContext.DostawaDetail.AsNoTracking().Include(x => x.Dostawa)
                .Where(x => x.DostawaId == data.DostawaId && x.PrzychodChildToDostawaDetailId == null)
                .Select(x => new DostawaDetailCopyDb
                {
                    DostawaId = x.DostawaId,
                    TowarId = x.TowarId,
                    AdditionalInfo = x.AdditionalInfo,
                    Id = 0,
                    OriginalId = x.Id,
                    Price = x.Price,
                    Quantity = x.Quantity,
                    Vat_IdStawki = x.Vat_IdStawki,
                    Vat_WartoscStawki = x.Vat_WartoscStawki
                }).ToListAsync();

            var queryCopy = await _dbContext.DostawaDetailsCopy.AsNoTracking().Include(x => x.Dostawa).Where(x => x.DostawaId == data.DostawaId).ToListAsync();

            var count = query.Concat(queryCopy).Count();
            var together = query.Concat(queryCopy).OrderBy(x => x.OriginalId).ThenBy(x => x.Id).Skip(data.PageNumber * data.ItemsOnPage).Take(data.ItemsOnPage).ToList();

            var towarNames = await _fireBirdDataService.GetTowaryByIds(together.DistinctBy(x => x.TowarId).Select(x => x.TowarId).ToList(), true);

            var detailsListWithDescription = together.Select(x => new DostawaDetailWithTowarDescription
            {
                Id = x.Id == 0 ? x.OriginalId : (x.OriginalId + 100000000),
                AdditionalInfo = x.AdditionalInfo,
                Price = x.Price,
                Quantity = x.Quantity,
                Vat_WartoscStawki = x.Vat_WartoscStawki?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                TowarName = towarNames.Where(y => y.Id == x.TowarId).Select(z => $"{z.NAZWA} ({z.JEDNOSTKA})").First().ToString()
            }).ToList();

            return new DostawaDetailsResponse { Total = count, Results = detailsListWithDescription };
        }

        public async Task<List<DostawaDetailActionHistory>> GetDostawaHistory(int dostawaId)
        {
            if (currentUserRole != UserRole.Admin && currentUserRole != UserRole.Magazynier)
            {
                throw new BadHttpRequestException("Brak uprawnień.");
            }

            var dostawa = await _dbContext.Dostawa.AsNoTracking()
                .Include(x => x.OwnedBy)
                .Include(x => x.DostawaDetails)
                    .ThenInclude(x => x.RozwagaToDostawaDetail)
                .Include(x => x.DostawaDetails)
                    .ThenInclude(x => x.RozchodToDostawaDetail)
                .Include(x => x.DostawaDetails)
                    .ThenInclude(x => x.MagazynToWydanieDetail)
                    .ThenInclude(x => x.WydanieDetails)
                    .ThenInclude(x => x.Wydanie)
                .Include(x => x.DostawaDetails)
                    .ThenInclude(x => x.MagazynToWydanieDetail)
                    .ThenInclude(x => x.ZwrotToMagazynToWydanieDetail)
                .Include(x => x.DostawaDetails)
                    .ThenInclude(x => x.PrzychodToDostawaDetail)
                    .ThenInclude(x => x.DostawaDetailsPrzychodChilds)


                .Where(x => x.Id == dostawaId).OrderByDescending(x => x.Id).FirstOrDefaultAsync();

            if (dostawa == default)
            {
                throw new BadHttpRequestException("Nie ma takiej dostawy.");
            }

            var allTowary = await _fireBirdDataService.GetAllTowary();

            var dostawaDetailsDb = dostawa.DostawaDetails.Where(x => x.PrzychodChildToDostawaDetailId == null).ToList();

            var results = new List<DostawaDetailActionHistory>();

            foreach (var dostawaDetailDb in dostawaDetailsDb)
            {
                var dostawaDetail = new DostawaDetailActionHistory
                {
                    Id = dostawaDetailDb.Id,
                    PzInfo = {
                            dostawaDetailDb.Dostawa.OwnedBy.UserName,
                            dostawaDetailDb.Dostawa.NumberPz,
                            dostawaDetailDb.Dostawa.NumberWz
                        },
                    OperationName = "Detal z PZ",
                    AdditionalInfo = dostawaDetailDb.AdditionalInfo,
                    Price = dostawaDetailDb.Price,
                    Quantity = dostawaDetailDb.Quantity,
                    TowarName = allTowary.Where(x => x.Key == dostawaDetailDb.TowarId).First().Label,
                    Barcode = dostawaDetailDb.Barcode + (dostawaDetailDb.ApprovedWhileGgn ? "*" : String.Empty),
                    CreatedDate = dostawaDetailDb.Dostawa.ApprovedDate
                };

                var mag = await _dbContext.Magazyn.FirstOrDefaultAsync(x => x.DostawaDetailId == dostawaDetailDb.Id);
                dostawaDetail.CurrentlyInMagazyn = mag?.Quantity;

                dostawaDetail.Actions = await BuildDostawaTree(dostawaDetailDb, allTowary);
                results.Add(dostawaDetail);
            }

            return results;
        }

        private async Task<List<List<DostawaDetailActionHistory>>> BuildDostawaTree(DostawaDetailDb dostawaDetailDb, List<IdAndKeyAndLabel> allTowary)
        {
            List<List<DostawaDetailActionHistory>> dostawaDetailActionHistory = new List<List<DostawaDetailActionHistory>>();

            if (dostawaDetailDb.RozwagaToDostawaDetail.Any())
            {
                foreach (var item in dostawaDetailDb.RozwagaToDostawaDetail)
                {
                    dostawaDetailActionHistory.Add(new List<DostawaDetailActionHistory>
                        {
                            new DostawaDetailActionHistory {
                                Id = item.Id,
                                OperationName = "Rozwaga",
                                AdditionalInfo = item.Note,
                                Quantity = item.Quantity,
                                CreatedDate = item.CreatedDate
                            }
                        });
                }
            }

            if (dostawaDetailDb.RozchodToDostawaDetail.Any())
            {
                foreach (var item in dostawaDetailDb.RozchodToDostawaDetail)
                {
                    dostawaDetailActionHistory.Add(new List<DostawaDetailActionHistory>
                        {
                            new DostawaDetailActionHistory {
                                Id = item.Id,
                                OperationName = "RW",
                                AdditionalInfo = item.Note,
                                Quantity = item.Quantity,
                                CreatedDate = item.CreatedDate
                            }
                        });
                }
            }

            if (dostawaDetailDb.MagazynToWydanieDetail.Any())
            {
                foreach (var item in dostawaDetailDb.MagazynToWydanieDetail)
                {
                    dostawaDetailActionHistory.Add(new List<DostawaDetailActionHistory>
                        {
                            new DostawaDetailActionHistory {
                                Id = item.WydanieDetails.WydanieId,
                                OperationName = "Wydanie",
                                Quantity = item.Quantity,
                                CreatedDate = item.WydanieDetails.Wydanie.Completed ? item.WydanieDetails.Wydanie.CompletedDate : DateTime.MaxValue,
                                Completed = item.WydanieDetails.Wydanie.Completed,
                                WzInfo = {
                                    Mappers.GetWzNumber(item.WydanieDetails.Wydanie.WzNumber, item.WydanieDetails.Wydanie.WzMonth),
                                    _fireBirdDataService.GetDostawcaById(new List<int>(){ item.WydanieDetails.Wydanie.OdbiorcaId}).Result.First().Label
                                },
                                Export = item.Export
                            }
                        });
                    if (item.ZwrotToMagazynToWydanieDetail != null)
                    {
                        dostawaDetailActionHistory.Add(new List<DostawaDetailActionHistory>
                            {
                                new DostawaDetailActionHistory {
                                    Id = item.ZwrotToMagazynToWydanieDetail.Id,
                                    OperationName = "ZZ",
                                    AdditionalInfo = item.ZwrotToMagazynToWydanieDetail.Note,
                                    Quantity = item.ZwrotToMagazynToWydanieDetail.Quantity,
                                    CreatedDate = item.ZwrotToMagazynToWydanieDetail.CreatedDate
                                }
                            });
                    }
                }
            }

            dostawaDetailActionHistory = dostawaDetailActionHistory.OrderBy(a => a.First().CreatedDate).ToList();

            if (dostawaDetailDb.PrzychodToDostawaDetail.Any())
            {
                var list = new List<DostawaDetailActionHistory>();

                foreach (var item in dostawaDetailDb.PrzychodToDostawaDetail)
                {
                    foreach (var child in item.DostawaDetailsPrzychodChilds)
                    {
                        var mag = await _dbContext.Magazyn.FirstOrDefaultAsync(x => x.DostawaDetailId == child.Id);

                        var dostawaDetailFromChild = await _dbContext.DostawaDetail.AsNoTracking()
                            .Include(x => x.RozwagaToDostawaDetail)
                            .Include(x => x.RozchodToDostawaDetail)
                            .Include(x => x.MagazynToWydanieDetail)
                                .ThenInclude(x => x.WydanieDetails)
                                .ThenInclude(x => x.Wydanie)
                            .Include(x => x.MagazynToWydanieDetail)
                                .ThenInclude(x => x.ZwrotToMagazynToWydanieDetail)
                            .Include(x => x.PrzychodToDostawaDetail)
                                .ThenInclude(x => x.DostawaDetailsPrzychodChilds)
                            .Where(x => x.Id == child.Id).FirstOrDefaultAsync();

                        list.Add(new DostawaDetailActionHistory
                        {
                            Id = item.Id,
                            OperationName = item.WithPriceValidation ? "PW" : "ZW",
                            AdditionalInfo = item.Note,
                            Price = child.Price,
                            Quantity = child.Quantity,
                            PwZwInitialQuantity = item.Quantity,
                            CreatedDate = item.CreatedDate,
                            TowarName = allTowary.Where(x => x.Key == child.TowarId).First().Label,
                            Actions = dostawaDetailFromChild != null ?
                                await BuildDostawaTree(dostawaDetailFromChild, allTowary) :
                                new List<List<DostawaDetailActionHistory>>(),
                            CurrentlyInMagazyn = mag?.Quantity
                        });
                    }
                }

                dostawaDetailActionHistory.Add(list);
            }

            return dostawaDetailActionHistory;
        }
    }
}
