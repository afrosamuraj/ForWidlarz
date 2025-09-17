using X.Models;
using X.Database;
using Microsoft.EntityFrameworkCore;
using System.Data;
using X.Models.DB;

namespace X.Services
{
    public class DriverService : IDriverService
    {
        private readonly HttpContext _httpContext;
        private readonly DatabaseContext _dbContext;

        private readonly UserRole currentUserRole;
        private readonly int currentUserId;

        public DriverService(IHttpContextAccessor httpContext, DatabaseContext dbContext)
        {
            _httpContext = httpContext.HttpContext!;
            _dbContext = dbContext;

            currentUserRole = (UserRole)Enum.Parse(typeof(UserRole), _httpContext.Request.Headers[AppConfig.UserRole].ToString());
            currentUserId = Convert.ToInt32(_httpContext.Request.Headers[AppConfig.UserId].ToString());
        }

        public async Task<DriverResponse> GetAllDrivers(DriverRequest data)
        {
            if (currentUserRole == UserRole.Dostawca)
            {
                throw new BadHttpRequestException("Brak uprawnień.");
            }

            var queryCount = _dbContext.Driver.AsNoTracking();
            var query = _dbContext.Driver.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(data.Search))
            {
                queryCount = queryCount.Where(x => x.DriverName.Contains(data.Search) || x.DriverNumber.Contains(data.Search));
                query = query.Where(x => x.DriverName.Contains(data.Search) || x.DriverNumber.Contains(data.Search));
            }

            query = query.OrderBy(x => x.Id).Skip(data.PageNumber * data.ItemsOnPage).Take(data.ItemsOnPage);

            List<DriverDb> response = await query.ToListAsync();
            int count = await queryCount.CountAsync();

            return new DriverResponse { Total = count, Results = response };
        }

        public async Task<string> CreateDriver(CreateDriver data)
        {
            if (currentUserRole == UserRole.Dostawca)
            {
                throw new BadHttpRequestException("Brak uprawnień.");
            }
            if (String.IsNullOrWhiteSpace(data.DriverName) || String.IsNullOrWhiteSpace(data.DriverNumber))
            {
                throw new BadHttpRequestException("Nazwa i numer kierowcy muszą być uzupełnione.");
            }

            _dbContext.Driver.Add(new DriverDb()
            {
                DriverName = data.DriverName,
                DriverNumber = data.DriverNumber
            });
            await _dbContext.SaveChangesAsync();

            return "Kierowca stworzony.";
        }

        public async Task<string> EditDriver(DriverDb data)
        {
            if (currentUserRole == UserRole.Dostawca)
            {
                throw new BadHttpRequestException("Brak uprawnień.");
            }

            var driver = await _dbContext.Driver.Where(x => x.Id == data.Id).FirstOrDefaultAsync();

            if (driver == default)
            {
                throw new BadHttpRequestException("Kerowca nie istnieje.");
            }

            driver.DriverName = data.DriverName;
            driver.DriverNumber = data.DriverNumber;

            await _dbContext.SaveChangesAsync();

            return "Kierowca zaktualizowany.";
        }

        public async Task<string> RemoveDrivers(ListOfIds driverIds)
        {
            if (currentUserRole == UserRole.Dostawca)
            {
                throw new BadHttpRequestException("Brak uprawnień.");
            }

            var driversToRemove = driverIds.Ids.Select(x => new DriverDb { Id = x }).ToList();

            _dbContext.Driver.RemoveRange(driversToRemove);
            await _dbContext.SaveChangesAsync();

            if (driverIds.Ids.Count > 1)
            {
                return "Kierowcy usunięci.";
            }
            return "Kierowca usunięty.";
        }
    }
}
